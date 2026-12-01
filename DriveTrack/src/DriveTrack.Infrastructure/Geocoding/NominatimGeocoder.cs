using System.Globalization;
using System.Net;
using System.Text.Json;
using DriveTrack.Application.Abstractions.Outbound;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DriveTrack.Infrastructure.Geocoding;

/// <summary>
/// Never throws: every failure answers null or an empty list. Query strings use the invariant
/// culture (uk-UA writes 50,4501). Requests are paced here, the one place every request passes.
/// </summary>
internal sealed class NominatimGeocoder(
    HttpClient http,
    IOptions<GeocoderOptions> options,
    TimeProvider timeProvider,
    ILogger<NominatimGeocoder> logger) : IGeocoder, IDisposable
{
    private readonly GeocoderOptions _options = options.Value;

    /// <summary>Guards the pacing gate only; released before the request is sent.</summary>
    private readonly SemaphoreSlim _turn = new(1, 1);

    private long? _lastStartedAt;

    public async Task<string?> DescribeAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.Endpoint))
        {
            return null;
        }

        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"{_options.Endpoint}?format=json&lat={latitude}&lon={longitude}");

        using var document = await ReadAsync(url, "reverse lookup", cancellationToken);

        if (document is null)
        {
            return null;
        }

        // Nominatim answers a refusal as a 200 carrying {"error": ...}, so check the shape, not the status.
        return document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("display_name", out var name)
            && name.ValueKind == JsonValueKind.String
                ? name.GetString()
                : null;
    }

    public async Task<IReadOnlyList<GeocodedPlace>> SearchAsync(
        string query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(_options.SearchEndpoint))
        {
            return [];
        }

        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"{_options.SearchEndpoint}?format=json&limit={MaximumMatches}&q={Uri.EscapeDataString(query)}");

        using var document = await ReadAsync(url, "forward search", cancellationToken);

        if (document is null || document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var places = new List<GeocodedPlace>();

        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (Place(element) is { } place)
            {
                places.Add(place);
            }
        }

        return places;
    }

    private const int MaximumMatches = 5;

    /// <summary>Range-checked here because MapLocation's constructor throws, and this data comes from outside.</summary>
    private static GeocodedPlace? Place(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!element.TryGetProperty("display_name", out var name)
            || name.ValueKind != JsonValueKind.String
            || name.GetString() is not { Length: > 0 } address)
        {
            return null;
        }

        if (Coordinate(element, "lat") is not { } latitude
            || Coordinate(element, "lon") is not { } longitude)
        {
            return null;
        }

        // Negated ranges so NaN (which double.TryParse accepts) is rejected too.
        if (latitude is not (>= -90 and <= 90) || longitude is not (>= -180 and <= 180))
        {
            return null;
        }

        return new GeocodedPlace(address, latitude, longitude);
    }

    /// <summary>Nominatim writes coordinates as JSON strings.</summary>
    private static double? Coordinate(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String
            && double.TryParse(
                value.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed)
                ? parsed
                : null;
    }

    /// <summary>Catches everything by contract: a geocoder is never the reason an operation fails.</summary>
    private async Task<JsonDocument?> ReadAsync(
        string url,
        string operation,
        CancellationToken cancellationToken)
    {
        try
        {
            // One deadline for the gate wait and the wire call together, on the injected clock.
            using var deadline = new CancellationTokenSource(
                TimeSpan.FromSeconds(_options.TimeoutSeconds),
                timeProvider);

            using var budget = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                deadline.Token);

            // Inside the try: a caller's already-disposed token source must not escape as an exception.
            if (!await WaitForTurnAsync(operation, budget.Token))
            {
                return null;
            }

            // Set per request so the header uses the validated options, not a value bound at registration.
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url, UriKind.Absolute));
            request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);

            using var response = await http.SendAsync(request, budget.Token);

            if (!response.IsSuccessStatusCode)
            {
                // 429/403/503 mean the pacing is wrong for this provider; log them distinctly.
                if (response.StatusCode is HttpStatusCode.TooManyRequests
                    or HttpStatusCode.Forbidden
                    or HttpStatusCode.ServiceUnavailable)
                {
                    logger.LogWarning(
                        "Geocoder {Operation} was refused by the provider (status {Status}, "
                            + "Retry-After: {RetryAfter}) — a rate limit, a block or load shedding. "
                            + "The address is absent. Consider raising "
                            + "'Geocoder__MinimumRequestIntervalMilliseconds'.",
                        operation,
                        (int)response.StatusCode,
                        response.Headers.RetryAfter?.ToString() ?? "not sent");
                }

                return null;
            }

            var body = await response.Content.ReadAsStringAsync(budget.Token);

            return JsonDocument.Parse(body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Geocoder {Operation} failed before an answer could be read. The address is absent.",
                operation);

            return null;
        }
    }

    private async Task<bool> WaitForTurnAsync(string operation, CancellationToken deadline)
    {
        var interval = TimeSpan.FromMilliseconds(_options.MinimumRequestIntervalMilliseconds);

        if (interval <= TimeSpan.Zero)
        {
            return true;
        }

        try
        {
            await _turn.WaitAsync(deadline);

            try
            {
                if (_lastStartedAt is { } previous
                    && interval - timeProvider.GetElapsedTime(previous) is { Ticks: > 0 } remaining)
                {
                    await Task.Delay(remaining, timeProvider, deadline);
                }

                _lastStartedAt = timeProvider.GetTimestamp();
            }
            finally
            {
                _turn.Release();
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            // Logged distinctly: the caller cannot tell a paced skip from a missing address.
            logger.LogWarning(
                "Geocoder {Operation} was skipped at the request pacing gate before reaching the "
                    + "provider, after waiting for its turn. The address is absent.",
                operation);

            return false;
        }
        catch (Exception exception)
        {
            // Not a pacing problem (e.g. a disposed semaphore at shutdown), so do not log it as one.
            logger.LogWarning(
                exception,
                "Geocoder {Operation} could not pass the request pacing gate. The address is absent.",
                operation);

            return false;
        }
    }

    public void Dispose()
    {
        _turn.Dispose();
        http.Dispose();
    }
}
