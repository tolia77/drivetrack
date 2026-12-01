using System.Net;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Authorization;

/// <summary>
/// Searches raw response bytes rather than trusting DTO shapes. Each absence is paired with a
/// dispatcher read of the same route, so an empty response cannot pass for a withheld one.
/// </summary>
public class DisclosureBoundaryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_client_is_never_told_the_name_of_the_driver_carrying_their_parcel()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        foreach (var path in PartyRoutes(world))
        {
            var body = await BodyAsync(world, path, world.ClientA.Token, cancellationToken);

            Assert.DoesNotContain(
                AuthorizationWorld.DriverALastName, body, StringComparison.Ordinal);
            Assert.DoesNotContain(AuthorizationWorld.DriverAName, body, StringComparison.Ordinal);

            Assert.DoesNotContain(
                AuthorizationWorld.DriverAFirstName, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_same_routes_hand_dispatch_the_driver_by_name()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var timeline = await BodyAsync(
            world,
            $"/api/deliveries/{world.DeliveryId}/timeline",
            world.DispatcherToken,
            cancellationToken);

        var proof = await BodyAsync(
            world,
            $"/api/deliveries/{world.DeliveryId}/proof",
            world.DispatcherToken,
            cancellationToken);

        var board = await BodyAsync(
            world, $"/api/deliveries/{world.DeliveryId}", world.DispatcherToken, cancellationToken);

        Assert.Contains(AuthorizationWorld.DriverALastName, timeline, StringComparison.Ordinal);
        Assert.Contains(AuthorizationWorld.DriverALastName, proof, StringComparison.Ordinal);
        Assert.Contains(AuthorizationWorld.DriverALastName, board, StringComparison.Ordinal);

        Assert.Contains(AuthorizationWorld.DriverAFirstName, timeline, StringComparison.Ordinal);
        Assert.Contains(AuthorizationWorld.DriverAName, timeline, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_clients_timeline_still_says_which_role_moved_the_parcel()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        using var response = await DeliveryApi.TimelineAsync(
            world.Client, world.ClientA.Token, world.DeliveryId, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var entries = (await FleetApi.DataAsync(response, cancellationToken)).EnumerateArray().ToArray();

        Assert.NotEmpty(entries);

        foreach (var entry in entries)
        {
            Assert.Equal(
                System.Text.Json.JsonValueKind.Null,
                entry.GetProperty("actorName").ValueKind);

            Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("actorRole").GetString()));
        }

        Assert.Contains(entries, entry => entry.GetProperty("actorRole").GetString() == "Driver");
    }

    [Fact]
    public async Task A_driver_is_never_told_their_clients_name_telephone_number_or_email()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        foreach (var path in PartyRoutes(world))
        {
            var body = await BodyAsync(world, path, world.DriverA.Token, cancellationToken);

            Assert.DoesNotContain(AuthorizationWorld.ClientAPhone, body, StringComparison.Ordinal);
            Assert.DoesNotContain(world.ClientA.Email, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                AuthorizationWorld.ClientALastName, body, StringComparison.Ordinal);
            Assert.DoesNotContain(
                AuthorizationWorld.ClientAFirstName, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_client_roster_does_carry_the_number_the_driver_never_sees()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var roster = await BodyAsync(world, "/api/clients", world.DispatcherToken, cancellationToken);

        Assert.Contains(AuthorizationWorld.ClientAPhone, roster, StringComparison.Ordinal);
        Assert.Contains(world.ClientA.Email, roster, StringComparison.OrdinalIgnoreCase);

        Assert.Contains(AuthorizationWorld.ClientALastName, roster, StringComparison.Ordinal);
        Assert.Contains(AuthorizationWorld.ClientAFirstName, roster, StringComparison.Ordinal);
    }

    private static string[] PartyRoutes(AuthorizationWorld world) =>
    [
        "/api/deliveries/mine",
        $"/api/deliveries/{world.DeliveryId}/timeline",
        $"/api/deliveries/{world.DeliveryId}/proof",
    ];

    private static async Task<string> BodyAsync(
        AuthorizationWorld world,
        string path,
        string token,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            world.Client, HttpMethod.Get, path, token, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(body), path + " answered nothing at all.");

        return body;
    }
}
