using System.Runtime.CompilerServices;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Deliveries;
using DriveTrack.Infrastructure.SideEffects;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Support;

// The fakes are thread-safe: the side-effect worker writes while the test reads.
internal static class OutboundPorts
{
    public static Action<IServiceCollection> Replace(
        FakeGeocoder geocoder,
        FakeEmailSender sender,
        FakeAssetStore? assets = null) =>
        services =>
        {
            services.AddSingleton<IGeocoder>(geocoder);
            services.AddSingleton<IEmailSender>(sender);

            if (assets is not null)
            {
                services.AddSingleton<IAssetStore>(assets);
            }
        };

    public static Action<IServiceCollection> Replace(FakeAssetStore assets) =>
        services => services.AddSingleton<IAssetStore>(assets);

    // Waits on the queue's own signal rather than a delay.
    public static Task DrainAsync(ApiFactory factory, CancellationToken cancellationToken) =>
        factory.Services
            .GetRequiredService<DeliverySideEffectQueue>()
            .WhenIdleAsync(cancellationToken);
}

internal sealed class FakeGeocoder : IGeocoder
{
    private readonly Lock _gate = new();
    private readonly List<(double Latitude, double Longitude)> _described = [];
    private readonly List<string> _searched = [];

    public string? Address { get; set; }

    public Exception? Failure { get; set; }

    // Fails only matching points, so a test can show one point's failure does not discard the other's address.
    public Func<double, double, bool>? FailsFor { get; set; }

    public Exception PointFailure { get; set; } =
        new HttpRequestException("This point could not be described.");

    // Holds a lookup with the answer captured on the way in, so a test can move the point and check the
    // stale address is not written.
    public TaskCompletionSource? Gate { get; set; }

    // Signals the job is really in flight, or the race under test might never happen.
    public TaskCompletionSource Arrived { get; } = new();

    public IReadOnlyList<GeocodedPlace> Matches { get; set; } = [];

    public IReadOnlyList<(double Latitude, double Longitude)> Described
    {
        get
        {
            lock (_gate)
            {
                return [.. _described];
            }
        }
    }

    public IReadOnlyList<string> Searched
    {
        get
        {
            lock (_gate)
            {
                return [.. _searched];
            }
        }
    }

    public async Task<string?> DescribeAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _described.Add((latitude, longitude));
        }

        // Recorded before throwing: "asked and failed" differs from "never asked".
        if (Failure is not null)
        {
            throw Failure;
        }

        var answer = Address;

        if (Gate is { } gate)
        {
            Arrived.TrySetResult();

            await gate.Task.WaitAsync(cancellationToken);
        }

        return FailsFor?.Invoke(latitude, longitude) == true ? throw PointFailure : answer;
    }

    public Task<IReadOnlyList<GeocodedPlace>> SearchAsync(
        string query,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _searched.Add(query);
        }

        return Task.FromResult(Matches);
    }
}

internal sealed class FakeAssetStore : IAssetStore
{
    private readonly Lock _gate = new();
    private readonly List<SavedAsset> _saved = [];
    private readonly List<string> _deleted = [];
    private readonly Dictionary<string, StoredBytes> _objects = new(StringComparer.Ordinal);

    // Token is recorded because the capture deliberately does not pass the request's token once the row is committed.
    internal sealed record SavedAsset(
        string Key,
        string ContentType,
        byte[] Content,
        CancellationToken Token);

    private sealed record StoredBytes(byte[] Content, DateTimeOffset LastModified);

    public Exception? Failure { get; set; }

    public Exception? MintingFailure { get; set; }

    public Exception? ListingFailure { get; set; }

    // Lists every object whatever the prefix, as a store with a broken filter would, so a test can show
    // the caller's own prefix check holds.
    public bool IgnoresPrefix { get; set; }

    // Refuses only matching keys, so a test can show one refused delete does not strand the rest.
    public Func<string, bool>? DeleteRefusedFor { get; set; }

    public bool Empty { get; set; }

    // Stamps each save's last-modified; a test that ages objects passes the same clock the sweeper reads.
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    public IReadOnlyList<SavedAsset> Saved
    {
        get
        {
            lock (_gate)
            {
                return [.. _saved];
            }
        }
    }

    public IReadOnlyList<string> Deleted
    {
        get
        {
            lock (_gate)
            {
                return [.. _deleted];
            }
        }
    }

    public IReadOnlyList<string> Keys
    {
        get
        {
            lock (_gate)
            {
                return [.. _objects.Keys.Order(StringComparer.Ordinal)];
            }
        }
    }

    // Places an object directly, with the age a test needs, as if written by an earlier capture.
    public void Put(string key, DateTimeOffset lastModified, byte[]? content = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        lock (_gate)
        {
            _objects[key] = new StoredBytes(content ?? [1, 2, 3], lastModified);
        }
    }

    // Records nothing: a capture mints keys and may still be refused.
    public string NewKey(string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        if (MintingFailure is not null)
        {
            throw MintingFailure;
        }

        return "proof/" + Guid.NewGuid().ToString("N");
    }

    public async Task SaveAsync(
        string key,
        Stream content,
        string contentType,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(content);

        if (Failure is not null)
        {
            throw Failure;
        }

        // Copied: the caller disposes the source stream after the capture.
        using var buffer = new MemoryStream();

        await content.CopyToAsync(buffer, cancellationToken);

        var bytes = buffer.ToArray();

        lock (_gate)
        {
            _objects[key] = new StoredBytes(bytes, Clock.GetUtcNow());
            _saved.Add(new SavedAsset(key, contentType, bytes, cancellationToken));
        }
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (Empty)
        {
            return Task.FromResult<Stream?>(null);
        }

        lock (_gate)
        {
            return Task.FromResult<Stream?>(
                _objects.TryGetValue(key, out var stored)
                    ? new MemoryStream(stored.Content, writable: false)
                    : null);
        }
    }

    public async IAsyncEnumerable<StoredObject> ListAsync(
        string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        await Task.Yield();

        if (ListingFailure is not null)
        {
            throw ListingFailure;
        }

        StoredObject[] page;

        lock (_gate)
        {
            page = [.. _objects
                .Where(entry => IgnoresPrefix || entry.Key.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => new StoredObject(entry.Key, entry.Value.LastModified))];
        }

        foreach (var stored in page)
        {
            cancellationToken.ThrowIfCancellationRequested();

            yield return stored;
        }
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (DeleteRefusedFor?.Invoke(key) == true)
        {
            return Task.FromException(new InvalidOperationException($"The store refused to delete '{key}'."));
        }

        // A key already gone counts as deleted, as it does on the real node.
        lock (_gate)
        {
            _objects.Remove(key);
            _deleted.Add(key);
        }

        return Task.CompletedTask;
    }
}

internal sealed class FakeEmailSender : IEmailSender
{
    private readonly Lock _gate = new();
    private readonly List<EmailMessage> _sent = [];

    public Exception? Failure { get; set; }

    public IReadOnlyList<EmailMessage> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        lock (_gate)
        {
            _sent.Add(message);
        }

        return Task.CompletedTask;
    }
}
