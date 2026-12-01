using System.Net;
using System.Text.Json;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Support;

internal static class DeliveryApi
{
    internal sealed record DriverCaller(int DriverId, string Token, string Email);

    internal sealed record ClientCaller(int ClientId, string Token, string Email);

    // Through POST /api/drivers: a Driver-role account without a driver row would fail the wrong check.
    public static async Task<DriverCaller> DriverAsync(
        HttpClient client,
        string dispatcherToken,
        int? vehicleId,
        CancellationToken cancellationToken)
    {
        var email = FleetApi.UniqueEmail();

        int driverId;

        using (var created = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/drivers",
                   dispatcherToken,
                   new
                   {
                       firstName = "Тарас",
                       lastName = "Шевченко",
                       email,
                       password = FleetApi.Password,
                       licenseNumber = Guid.NewGuid().ToString("N")[..10],
                       vehicleId,
                   },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            driverId = (await FleetApi.DataAsync(created, cancellationToken))
                .GetProperty("id")
                .GetInt32();
        }

        var token = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        return new DriverCaller(driverId, token, email);
    }

    public static async Task<ClientCaller> ClientAsync(
        HttpClient client,
        string dispatcherToken,
        CancellationToken cancellationToken,
        string? firstName = null,
        string? lastName = null)
    {
        var email = FleetApi.UniqueEmail();

        using (var registration = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/auth/register",
                   token: null,
                   new
                   {
                       firstName = firstName ?? "Олена",
                       lastName = lastName ?? "Петренко",
                       email,
                       phoneNumber = "+380441234567",
                       password = FleetApi.Password,
                       passwordConfirmation = FleetApi.Password,
                   },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        }

        var token = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        using var roster = await FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/clients", dispatcherToken, body: null, cancellationToken);

        var row = (await FleetApi.ItemsAsync(roster, cancellationToken))
            .EnumerateArray()
            .Single(candidate => candidate.GetProperty("email").GetString() == email);

        return new ClientCaller(row.GetProperty("clientId").GetInt32(), token, email);
    }

    public static async Task<int> VehicleAsync(
        HttpClient client,
        string dispatcherToken,
        decimal capacityKg,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/vehicles",
            dispatcherToken,
            new
            {
                model = "Рено Мастер",
                licensePlate = FleetApi.UniquePlate(),
                capacityKg,
                mileage = 42_000,
                nextMaintenanceDate = "2026-12-01",
            },
            cancellationToken);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetProperty("id").GetInt32();
    }

    public static object NewDelivery(
        decimal weight = 12.5m,
        int? driverId = null,
        int? clientId = null,
        string? notes = null,
        DateTimeOffset? windowEarliestAt = null,
        DateTimeOffset? windowLatestAt = null) =>
        new
        {
            pickup = new { latitude = 50.4501, longitude = 30.5234 },
            dropoff = new { latitude = 49.8397, longitude = 24.0297 },
            packageDetails = "Одна палета",
            packageWeightKg = weight,
            deliveryNotes = notes,
            windowEarliestAt,
            windowLatestAt,
            driverId,
            clientId,
        };

    public static async Task<int> PostAsync(
        HttpClient client,
        string dispatcherToken,
        object body,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client, HttpMethod.Post, "/api/deliveries", dispatcherToken, body, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetProperty("id").GetInt32();
    }

    public static object NewRequest(decimal weight = 12.5m, string? notes = null) =>
        new
        {
            pickup = new { latitude = 50.4501, longitude = 30.5234 },
            dropoff = new { latitude = 49.8397, longitude = 24.0297 },
            packageDetails = "Одна палета",
            packageWeightKg = weight,
            deliveryNotes = notes,
        };

    public static Task<HttpResponseMessage> RequestAsync(
        HttpClient client,
        string? token,
        object body,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/deliveries/requests",
            token,
            body,
            cancellationToken);

    public static Task<HttpResponseMessage> ChangeStatusAsync(
        HttpClient client,
        string? token,
        int deliveryId,
        DeliveryStatus status,
        CancellationToken cancellationToken,
        string? note = null) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            $"/api/deliveries/{deliveryId}/status",
            token,

            new { status = status.ToString(), note },
            cancellationToken);

    public static Task<HttpResponseMessage> AddNoteAsync(
        HttpClient client,
        string? token,
        int deliveryId,
        string? note,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            $"/api/deliveries/{deliveryId}/timeline",
            token,
            new { note },
            cancellationToken);

    public static Task<HttpResponseMessage> TimelineAsync(
        HttpClient client,
        string? token,
        int deliveryId,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            $"/api/deliveries/{deliveryId}/timeline",
            token,
            body: null,
            cancellationToken);

    public static async Task<JsonElement[]> EntriesAsync(
        HttpClient client,
        string token,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        using var response = await TimelineAsync(client, token, deliveryId, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return [.. (await FleetApi.DataAsync(response, cancellationToken)).EnumerateArray()];
    }

    public static async Task<string?> StatusAsync(
        HttpClient client,
        string dispatcherToken,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            $"/api/deliveries/{deliveryId}",
            dispatcherToken,
            body: null,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await FleetApi.DataAsync(response, cancellationToken))
            .GetProperty("status")
            .GetString();
    }

    public static Task<string> DispatcherAsync(
        ApiFactory factory,
        HttpClient client,
        CancellationToken cancellationToken) =>
        FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
}
