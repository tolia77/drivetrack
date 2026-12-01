using System.Net;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Deliveries;

public class DeliveryDisclosureTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_driver_is_shown_their_own_deliveries_and_no_others()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var other = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var mine = new[]
        {
            await DeliveryApi.PostAsync(
                client, dispatcher, DeliveryApi.NewDelivery(driverId: driver.DriverId), cancellationToken),
            await DeliveryApi.PostAsync(
                client, dispatcher, DeliveryApi.NewDelivery(driverId: driver.DriverId), cancellationToken),
        };

        await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(driverId: other.DriverId), cancellationToken);
        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);
        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        var rows = await MineAsync(client, driver.Token, query: string.Empty, cancellationToken);

        Assert.Equal(
            Enumerable.Reverse(mine),
            rows.Select(row => row.GetProperty("id").GetInt32()).ToArray());
    }

    [Fact]
    public async Task A_client_is_shown_their_own_deliveries_and_no_others()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var other = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var mine = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(clientId: requester.ClientId), cancellationToken);

        await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(clientId: other.ClientId), cancellationToken);
        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);
        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);
        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        var rows = await MineAsync(client, requester.Token, query: string.Empty, cancellationToken);

        Assert.Equal(mine, Assert.Single(rows).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Neither_party_learns_who_the_other_is()
    {
        // Checked on the serialized body: a typed read only sees the fields someone remembered to check.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: requester.ClientId),
            cancellationToken);

        foreach (var token in new[] { driver.Token, requester.Token })
        {
            using var response = await FleetApi.SendAsync(
                client, HttpMethod.Get, "/api/deliveries/mine", token, body: null, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            Assert.DoesNotContain("Шевченко", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Петренко", body, StringComparison.Ordinal);

            foreach (var row in JsonDocument.Parse(body).RootElement.GetProperty("data").GetProperty("items").EnumerateArray())
            {
                Assert.False(row.TryGetProperty("driver", out _));
                Assert.False(row.TryGetProperty("client", out _));
                Assert.False(row.TryGetProperty("driverId", out _));
                Assert.False(row.TryGetProperty("clientId", out _));
            }
        }
    }

    [Fact]
    public async Task A_page_is_scoped_in_the_query_rather_than_filtered_after_it()
    {
        // The driver's ten are seeded first: newest-first ordering would otherwise put them on the unscoped
        // first page and a post-filter would pass.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            for (var index = 0; index < 10; index++)
            {
                context.Deliveries.Add(Seed.NewDelivery(driverId: new DriverId(driver.DriverId)));
            }

            await context.SaveChangesAsync(cancellationToken);

            for (var index = 0; index < 90; index++)
            {
                context.Deliveries.Add(Seed.NewDelivery());
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        var rows = await MineAsync(client, driver.Token, "?offset=0&limit=10", cancellationToken);

        Assert.Equal(10, rows.Length);

        var second = await MineAsync(client, driver.Token, "?offset=10&limit=10", cancellationToken);

        Assert.Empty(second);
    }

    [Fact]
    public async Task The_dispatch_list_is_refused_to_a_driver_and_a_client_rather_than_narrowed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: requester.ClientId),
            cancellationToken);

        foreach (var token in new[] { driver.Token, requester.Token })
        {
            using var refused = await FleetApi.SendAsync(
                client, HttpMethod.Get, "/api/deliveries", token, body: null, cancellationToken);

            await FleetApi.AssertFailureAsync(
                refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }
    }

    [Fact]
    public async Task A_caller_who_runs_dispatch_gets_every_row_from_the_own_deliveries_route()
    {
        // A dispatcher's scope is unrestricted, so "mine" is every delivery for them.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(driverId: driver.DriverId), cancellationToken);
        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);
        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        var rows = await MineAsync(client, dispatcher, query: string.Empty, cancellationToken);

        Assert.Equal(3, rows.Length);

        foreach (var row in rows)
        {
            Assert.False(row.TryGetProperty("driver", out _));
            Assert.False(row.TryGetProperty("client", out _));
        }
    }

    [Fact]
    public async Task An_anonymous_caller_is_unauthenticated_on_both_routes()
    {
        // 401 not 403: session expiry branches on the difference.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        foreach (var path in new[] { "/api/deliveries", "/api/deliveries/mine" })
        {
            using var refused = await FleetApi.SendAsync(
                client, HttpMethod.Get, path, token: null, body: null, cancellationToken);

            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Unauthorized,
                ErrorCode.AUTH_UNAUTHENTICATED,
                cancellationToken);
        }
    }

    private static async Task<JsonElement[]> MineAsync(
        HttpClient client,
        string token,
        string query,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            "/api/deliveries/mine" + query,
            token,
            body: null,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return [.. (await FleetApi.ItemsAsync(response, cancellationToken)).EnumerateArray()];
    }
}
