using System.Globalization;
using System.Net;
using System.Text.Json;

namespace DriveTrack.Integration.Tests.Support;

internal static class ShiftApi
{
    public static Task<HttpResponseMessage> StartAsync(
        HttpClient client,
        string? token,
        int driverId,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client, HttpMethod.Post, "/api/shifts/start", token, new { driverId }, cancellationToken);

    public static Task<HttpResponseMessage> EndAsync(
        HttpClient client,
        string? token,
        int driverId,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client, HttpMethod.Post, "/api/shifts/end", token, new { driverId }, cancellationToken);

    public static Task<HttpResponseMessage> CreateAsync(
        HttpClient client,
        string? token,
        int driverId,
        DateTimeOffset startedAt,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/shifts",
            token,
            new { driverId, startedAt, endedAt },
            cancellationToken);

    // A dictionary body, so a field can be absent rather than present-and-null.
    public static Task<HttpResponseMessage> EditAsync(
        HttpClient client,
        string? token,
        int shiftId,
        CancellationToken cancellationToken,
        DateTimeOffset? startedAt = null,
        DateTimeOffset? endedAt = null,
        bool sendNullEnd = false)
    {
        var body = new Dictionary<string, object?>(StringComparer.Ordinal);

        if (startedAt is { } start)
        {
            body["startedAt"] = start;
        }

        if (endedAt is { } end)
        {
            body["endedAt"] = end;
        }

        if (sendNullEnd)
        {
            // Present and null: the reopen attempt the no-reopen rule refuses.
            body["endedAt"] = null;
        }

        return FleetApi.SendAsync(client, HttpMethod.Put, Path(shiftId), token, body, cancellationToken);
    }

    public static Task<HttpResponseMessage> DeleteAsync(
        HttpClient client,
        string? token,
        int shiftId,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client, HttpMethod.Delete, Path(shiftId), token, body: null, cancellationToken);

    public static Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string? token,
        int shiftId,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client, HttpMethod.Get, Path(shiftId), token, body: null, cancellationToken);

    public static Task<HttpResponseMessage> ListAsync(
        HttpClient client,
        string? token,
        CancellationToken cancellationToken,
        string query = "") =>
        FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/shifts" + query, token, body: null, cancellationToken);

    public static Task<HttpResponseMessage> ListOnDutyAsync(
        HttpClient client,
        string? token,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/shifts/on-duty", token, body: null, cancellationToken);

    public static async Task<int> StartedAsync(
        HttpClient client,
        string token,
        int driverId,
        CancellationToken cancellationToken)
    {
        using var response = await StartAsync(client, token, driverId, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetProperty("id").GetInt32();
    }

    public static async Task<int> RecordedAsync(
        HttpClient client,
        string token,
        int driverId,
        DateTimeOffset startedAt,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken)
    {
        using var response = await CreateAsync(
            client, token, driverId, startedAt, endedAt, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetProperty("id").GetInt32();
    }

    public static async Task<JsonElement[]> RowsAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return [.. (await FleetApi.ItemsAsync(response, cancellationToken)).EnumerateArray()];
    }

    private static string Path(int shiftId) =>
        "/api/shifts/" + shiftId.ToString(CultureInfo.InvariantCulture);
}
