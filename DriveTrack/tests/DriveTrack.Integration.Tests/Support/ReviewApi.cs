using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Support;

internal static class ReviewApi
{
    internal sealed record Carried(
        int DeliveryId,
        DeliveryApi.ClientCaller Client,
        DeliveryApi.DriverCaller Driver);

    // Driven through the real lifecycle: Pending -> Delivered is refused, and Delivered needs a proof or note.
    public static async Task<Carried> DeliveryAsync(
        HttpClient client,
        string dispatcherToken,
        CancellationToken cancellationToken,
        DeliveryStatus status = DeliveryStatus.Delivered,
        DeliveryApi.ClientCaller? existing = null)
    {
        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcherToken, 1_200m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcherToken, vehicleId, cancellationToken);
        var requester = existing
            ?? await DeliveryApi.ClientAsync(client, dispatcherToken, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcherToken,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: requester.ClientId),
            cancellationToken);

        if (status != DeliveryStatus.Pending)
        {
            await AdvanceAsync(client, driver.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken);
        }

        if (status is DeliveryStatus.Delivered or DeliveryStatus.Failed)
        {
            await AdvanceAsync(client, driver.Token, deliveryId, status, cancellationToken, "вручено");
        }

        return new Carried(deliveryId, requester, driver);
    }

    public static Task<HttpResponseMessage> WriteAsync(
        HttpClient client,
        string? token,
        int deliveryId,
        int rating,
        string? text,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/reviews",
            token,
            new { deliveryId, rating, text },
            cancellationToken);

    public static Task<HttpResponseMessage> ListAsync(
        HttpClient client,
        string? token,
        CancellationToken cancellationToken,
        string query = "") =>
        FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/reviews" + query, token, body: null, cancellationToken);

    public static Task<HttpResponseMessage> ListMineAsync(
        HttpClient client,
        string? token,
        CancellationToken cancellationToken,
        string query = "") =>
        FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/reviews/mine" + query, token, body: null, cancellationToken);

    public static Task<HttpResponseMessage> EditAsync(
        HttpClient client,
        string? token,
        int reviewId,
        int rating,
        string text,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            "/api/reviews/" + reviewId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            token,
            new { rating, text },
            cancellationToken);

    public static Task<HttpResponseMessage> DeleteAsync(
        HttpClient client,
        string? token,
        int reviewId,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Delete,
            "/api/reviews/" + reviewId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            token,
            body: null,
            cancellationToken);

    public static async Task<int> WrittenAsync(
        HttpClient client,
        string token,
        int deliveryId,
        int rating,
        CancellationToken cancellationToken,
        string text = "усе добре")
    {
        using var response = await WriteAsync(
            client, token, deliveryId, rating, text, cancellationToken);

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

    public static async Task<JsonElement[]> DriverRosterAsync(
        HttpClient client,
        string dispatcherToken,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/drivers", dispatcherToken, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return [.. (await FleetApi.ItemsAsync(response, cancellationToken)).EnumerateArray()];
    }

    private static async Task AdvanceAsync(
        HttpClient client,
        string driverToken,
        int deliveryId,
        DeliveryStatus status,
        CancellationToken cancellationToken,
        string? note = null)
    {
        using var response = await DeliveryApi.ChangeStatusAsync(
            client, driverToken, deliveryId, status, cancellationToken, note);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
