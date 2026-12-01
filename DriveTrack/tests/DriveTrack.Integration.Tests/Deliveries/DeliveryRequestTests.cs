using System.Net;
using System.Text.Json;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Integration.Tests.Deliveries;

public class DeliveryRequestTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_client_request_is_stored_pending_unassigned_and_attached_to_the_caller()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        int deliveryId;

        using (var created = await DeliveryApi.RequestAsync(
                   client,
                   requester.Token,
                   DeliveryApi.NewRequest(notes: "Подзвонити перед приїздом"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            var data = await FleetApi.DataAsync(created, cancellationToken);

            Assert.Equal(nameof(DeliveryStatus.Pending), data.GetProperty("status").GetString());
            Assert.Equal(12.5m, data.GetProperty("packageWeightKg").GetDecimal());
            Assert.Equal("Подзвонити перед приїздом", data.GetProperty("deliveryNotes").GetString());

            Assert.Equal(
                50.4501,
                data.GetProperty("pickup").GetProperty("point").GetProperty("latitude").GetDouble());

            deliveryId = data.GetProperty("id").GetInt32();
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var stored = await context.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken);

        Assert.Equal(new ClientId(requester.ClientId), stored.ClientId);
        Assert.Null(stored.DriverId);
        Assert.Equal(DeliveryStatus.Pending, stored.Status);

        Assert.Null(stored.WindowEarliestAt);
        Assert.Null(stored.WindowLatestAt);
    }

    [Fact]
    public async Task The_payload_a_client_gets_back_has_nowhere_to_put_a_driver_or_a_client()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        using var created = await DeliveryApi.RequestAsync(
            client, requester.Token, DeliveryApi.NewRequest(), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var data = await FleetApi.DataAsync(created, cancellationToken);

        Assert.False(data.TryGetProperty("driver", out _));
        Assert.False(data.TryGetProperty("client", out _));
        Assert.False(data.TryGetProperty("driverId", out _));
        Assert.False(data.TryGetProperty("clientId", out _));
    }

    [Fact]
    public async Task A_request_the_client_did_not_attach_is_still_attached_to_them()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var somebodyElse = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        int deliveryId;

        using (var created = await DeliveryApi.RequestAsync(
                   client,
                   requester.Token,
                   new
                   {
                       pickup = new { latitude = 50.4501, longitude = 30.5234 },
                       dropoff = new { latitude = 49.8397, longitude = 24.0297 },
                       packageDetails = "Одна палета",
                       packageWeightKg = 12.5m,
                       deliveryNotes = (string?)null,
                       clientId = somebodyElse.ClientId,
                       driverId = driver.DriverId,
                       status = nameof(DeliveryStatus.Delivered),
                   },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            deliveryId = (await FleetApi.DataAsync(created, cancellationToken))
                .GetProperty("id")
                .GetInt32();
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var stored = await context.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken);

        Assert.Equal(new ClientId(requester.ClientId), stored.ClientId);
        Assert.Null(stored.DriverId);
        Assert.Equal(DeliveryStatus.Pending, stored.Status);
    }

    [Fact]
    public async Task An_absent_note_is_stored_as_nothing_rather_than_as_whitespace()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        int deliveryId;

        using (var created = await DeliveryApi.RequestAsync(
                   client, requester.Token, DeliveryApi.NewRequest(notes: "   "), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            var data = await FleetApi.DataAsync(created, cancellationToken);

            Assert.Equal(JsonValueKind.Null, data.GetProperty("deliveryNotes").ValueKind);

            deliveryId = data.GetProperty("id").GetInt32();
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Null(
            (await context.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken))
                .DeliveryNotes);
    }

    [Fact]
    public async Task A_request_answers_without_an_address_and_carries_one_afterwards()
    {
        // The response has no address (the lookup isn't awaited), and the addresses arrive once the queue drains.
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Address = "Київ, Хрещатик, 1" };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        int deliveryId;

        using (var created = await DeliveryApi.RequestAsync(
                   client, requester.Token, DeliveryApi.NewRequest(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            var data = await FleetApi.DataAsync(created, cancellationToken);

            deliveryId = data.GetProperty("id").GetInt32();

            Assert.Equal(
                JsonValueKind.Null,
                data.GetProperty("pickup").GetProperty("address").ValueKind);
            Assert.Equal(
                JsonValueKind.Null,
                data.GetProperty("dropoff").GetProperty("address").ValueKind);
        }

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var stored = await context.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken);

        Assert.Equal("Київ, Хрещатик, 1", stored.PickupLocation.Address);
        Assert.Equal("Київ, Хрещатик, 1", stored.DropoffLocation.Address);

        Assert.Equal(
            new[] { (50.4501, 30.5234), (49.8397, 24.0297) },
            geocoder.Described);
    }

    [Fact]
    public async Task A_still_valid_token_for_a_deleted_client_row_is_refused_rather_than_failing_at_the_commit()
    {
        // A bearer token outlives a deleted client; the insert would hit FK 23503 (a 500), so this must be
        // AUTH_UNAUTHENTICATED.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, admin, cancellationToken);

        int userId;

        using (var roster = await FleetApi.SendAsync(
                   client, HttpMethod.Get, "/api/clients", admin, body: null, cancellationToken))
        {
            userId = (await FleetApi.ItemsAsync(roster, cancellationToken))
                .EnumerateArray()
                .Single(candidate => candidate.GetProperty("email").GetString() == requester.Email)
                .GetProperty("userId")
                .GetInt32();
        }

        using (var deleted = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Delete,
                   $"/api/clients/{userId}",
                   admin,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using (var refused = await DeliveryApi.RequestAsync(
                   client, requester.Token, DeliveryApi.NewRequest(), cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Unauthorized,
                ErrorCode.AUTH_UNAUTHENTICATED,
                cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task A_weight_of_zero_is_refused_by_name_and_nothing_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        using (var refused = await DeliveryApi.RequestAsync(
                   client, requester.Token, DeliveryApi.NewRequest(weight: 0m), cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);

            var fields = (await FleetApi.ReadAsync(refused, cancellationToken))
                .GetProperty("error")
                .GetProperty("fields")
                .EnumerateObject()
                .Select(property => property.Name)
                .ToArray();

            Assert.Contains(
                fields,
                name => name.StartsWith("packageWeightKg", StringComparison.Ordinal));
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task An_anonymous_caller_is_refused_and_nothing_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using (var refused = await DeliveryApi.RequestAsync(
                   client, token: null, DeliveryApi.NewRequest(), cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Unauthorized,
                ErrorCode.AUTH_UNAUTHENTICATED,
                cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task A_driver_is_refused_and_nothing_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        using (var refused = await DeliveryApi.RequestAsync(
                   client, driver.Token, DeliveryApi.NewRequest(), cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task Dispatch_and_the_administrator_are_refused_rather_than_handed_an_unattached_row()
    {
        // A dispatcher has no client row, so a null client id must be refused, not attached to nobody.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        foreach (var token in new[] { dispatcher, admin })
        {
            using var refused = await DeliveryApi.RequestAsync(
                client, token, DeliveryApi.NewRequest(), cancellationToken);

            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task A_client_account_with_no_client_row_is_refused_rather_than_widened()
    {
        // Arranged through the Identity port: registration always creates the clients row too.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var email = FleetApi.UniqueEmail();

        await using (var unitOfWork = await factory.Database.UnitOfWorkFactory
                         .CreateAsync(cancellationToken))
        {
            await unitOfWork.Users.EnsureRoleAsync(UserRole.Client, cancellationToken);

            await unitOfWork.Users.CreateAsync(
                new NewUserAccount("Олена", "Петренко", email),
                FleetApi.Password,
                UserRole.Client,
                cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
        }

        var token = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        using (var refused = await DeliveryApi.RequestAsync(
                   client, token, DeliveryApi.NewRequest(), cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task The_request_appears_on_the_clients_own_list_and_on_dispatchs_board()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        int deliveryId;

        using (var created = await DeliveryApi.RequestAsync(
                   client, requester.Token, DeliveryApi.NewRequest(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            deliveryId = (await FleetApi.DataAsync(created, cancellationToken))
                .GetProperty("id")
                .GetInt32();
        }

        using (var mine = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Get,
                   "/api/deliveries/mine",
                   requester.Token,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, mine.StatusCode);

            var row = (await FleetApi.ItemsAsync(mine, cancellationToken))
                .EnumerateArray()
                .Single(candidate => candidate.GetProperty("id").GetInt32() == deliveryId);

            Assert.Equal(nameof(DeliveryStatus.Pending), row.GetProperty("status").GetString());
            Assert.False(row.TryGetProperty("driver", out _));
        }

        using (var board = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Get,
                   "/api/deliveries",
                   dispatcher,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, board.StatusCode);

            var row = (await FleetApi.ItemsAsync(board, cancellationToken))
                .EnumerateArray()
                .Single(candidate => candidate.GetProperty("id").GetInt32() == deliveryId);

            Assert.Equal(JsonValueKind.Null, row.GetProperty("driver").ValueKind);
            Assert.Equal(requester.ClientId, row.GetProperty("client").GetProperty("id").GetInt32());
            Assert.Contains(
                "Петренко",
                row.GetProperty("client").GetProperty("name").GetString()!,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_client_already_holding_a_full_page_still_sees_the_request_they_just_made()
    {
        // The screen fetches one page of 100 with no pager; 100 existing rows plus the new one overflow it, so
        // only newest-first ordering puts the request on screen.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            for (var index = 0; index < ListDeliveriesQueryValidator.MaximumLimit; index++)
            {
                context.Deliveries.Add(Seed.NewDelivery(clientId: new ClientId(requester.ClientId)));
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        int requested;

        using (var created = await DeliveryApi.RequestAsync(
                   client, requester.Token, DeliveryApi.NewRequest(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            requested = (await FleetApi.DataAsync(created, cancellationToken))
                .GetProperty("id")
                .GetInt32();
        }

        // No query string, because the screen sends none: this is the page /my-deliveries opens on.
        using (var mine = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Get,
                   "/api/deliveries/mine",
                   requester.Token,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, mine.StatusCode);

            var ids = (await FleetApi.ItemsAsync(mine, cancellationToken))
                .EnumerateArray()
                .Select(row => row.GetProperty("id").GetInt32())
                .ToArray();

            Assert.Equal(ListDeliveriesQueryValidator.MaximumLimit, ids.Length);

            Assert.Equal(requested, ids[0]);
        }

        using (var board = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Get,
                   "/api/deliveries",
                   dispatcher,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, board.StatusCode);

            var ids = (await FleetApi.ItemsAsync(board, cancellationToken))
                .EnumerateArray()
                .Select(row => row.GetProperty("id").GetInt32())
                .ToArray();

            Assert.Equal(requested, ids[0]);
        }
    }

    [Fact]
    public async Task Dispatch_assigns_a_driver_to_a_request_through_the_edit_path_it_already_has()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcher, 1000m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId, cancellationToken);

        int deliveryId;

        using (var created = await DeliveryApi.RequestAsync(
                   client, requester.Token, DeliveryApi.NewRequest(weight: 500m), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            deliveryId = (await FleetApi.DataAsync(created, cancellationToken))
                .GetProperty("id")
                .GetInt32();
        }

        using (var assigned = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new { driverId = driver.DriverId },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);

            var data = await FleetApi.DataAsync(assigned, cancellationToken);

            Assert.Equal(driver.DriverId, data.GetProperty("driver").GetProperty("id").GetInt32());

            Assert.Equal(requester.ClientId, data.GetProperty("client").GetProperty("id").GetInt32());
        }
    }

    [Fact]
    public async Task Assigning_a_driver_whose_vehicle_is_too_small_for_a_request_is_still_a_conflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcher, 1000m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId, cancellationToken);

        int deliveryId;

        using (var created = await DeliveryApi.RequestAsync(
                   client, requester.Token, DeliveryApi.NewRequest(weight: 1500m), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            deliveryId = (await FleetApi.DataAsync(created, cancellationToken))
                .GetProperty("id")
                .GetInt32();
        }

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new { driverId = driver.DriverId },
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY,
                cancellationToken);
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Null(
            (await context.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken))
                .DriverId);
    }

    [Fact]
    public async Task A_client_may_search_for_an_address_and_a_driver_may_not()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder
        {
            Matches = [new GeocodedPlace("Київ, вулиця Хрещатик, 1", 50.4472, 30.5222)],
        };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        using (var allowed = await SearchAsync(client, requester.Token, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

            Assert.Single((await FleetApi.DataAsync(allowed, cancellationToken)).EnumerateArray());
        }

        using (var refused = await SearchAsync(client, driver.Token, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }

        Assert.Equal(new[] { "Хрещатик" }, geocoder.Searched);
    }

    private static Task<HttpResponseMessage> SearchAsync(
        HttpClient client,
        string token,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            "/api/deliveries/places?query=" + Uri.EscapeDataString("Хрещатик"),
            token,
            body: null,
            cancellationToken);

    private static async Task AssertNoDeliveriesAsync(
        ApiFactory factory,
        CancellationToken cancellationToken)
    {
        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Empty(await context.Deliveries.ToListAsync(cancellationToken));
    }
}
