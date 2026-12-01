using System.Net;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Notifications;
using DriveTrack.Domain.Reviews;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Integration.Tests.Deliveries;

public class DeliveryManagementTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_delivery_needs_only_two_points_a_description_and_a_weight()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using var created = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/deliveries",
            dispatcher,
            DeliveryApi.NewDelivery(),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var data = await FleetApi.DataAsync(created, cancellationToken);

        Assert.Equal(nameof(DeliveryStatus.Pending), data.GetProperty("status").GetString());

        Assert.Equal(JsonValueKind.Null, data.GetProperty("driver").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("client").ValueKind);
        Assert.False(data.GetProperty("isOverdue").GetBoolean());

        Assert.Equal(50.4501, data.GetProperty("pickup").GetProperty("point").GetProperty("latitude").GetDouble());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("pickup").GetProperty("address").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("dropoff").GetProperty("address").ValueKind);

        Assert.False(data.TryGetProperty("proofOfDelivery", out _));
        Assert.False(data.TryGetProperty("review", out _));
    }

    [Fact]
    public async Task A_delivery_may_name_a_driver_and_a_client_and_the_summary_names_them_back()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        using var created = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/deliveries",
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: requester.ClientId),
            cancellationToken);

        var data = await FleetApi.DataAsync(created, cancellationToken);

        Assert.Equal(driver.DriverId, data.GetProperty("driver").GetProperty("id").GetInt32());
        Assert.Equal(requester.ClientId, data.GetProperty("client").GetProperty("id").GetInt32());

        Assert.Contains("Шевченко", data.GetProperty("driver").GetProperty("name").GetString()!, StringComparison.Ordinal);
        Assert.Contains("Петренко", data.GetProperty("client").GetProperty("name").GetString()!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_driver_that_does_not_exist_is_refused_by_name_and_nothing_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/deliveries",
                   dispatcher,
                   DeliveryApi.NewDelivery(driverId: 999999),
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.NotFound,
                ErrorCode.DELIVERY_DRIVER_NOT_FOUND,
                cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task A_client_that_does_not_exist_is_refused_by_name_and_nothing_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/deliveries",
                   dispatcher,
                   DeliveryApi.NewDelivery(clientId: 999999),
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.NotFound,
                ErrorCode.DELIVERY_CLIENT_NOT_FOUND,
                cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task A_parcel_heavier_than_the_assigned_driver_holds_is_refused_and_nothing_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcher, 1000m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId, cancellationToken);

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/deliveries",
                   dispatcher,
                   DeliveryApi.NewDelivery(weight: 1500m, driverId: driver.DriverId),
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY,
                cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task A_parcel_weighing_exactly_what_the_vehicle_carries_is_accepted()
    {
        // Inclusive boundary: the refusals on either side would also pass with `<`.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcher, 1000m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId, cancellationToken);

        using var created = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/deliveries",
            dispatcher,
            DeliveryApi.NewDelivery(weight: 1000m, driverId: driver.DriverId),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
    }

    [Fact]
    public async Task Two_parcels_that_each_fit_are_both_accepted_and_leave_the_fleet_free()
    {
        // Capacity is per parcel, not summed per driver.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var held = await DeliveryApi.VehicleAsync(client, dispatcher, 1000m, cancellationToken);
        var replacement = await DeliveryApi.VehicleAsync(client, dispatcher, 1000m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, held, cancellationToken);

        for (var parcel = 0; parcel < 2; parcel++)
        {
            using var created = await FleetApi.SendAsync(
                client,
                HttpMethod.Post,
                "/api/deliveries",
                dispatcher,
                DeliveryApi.NewDelivery(weight: 600m, driverId: driver.DriverId),
                cancellationToken);

            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        }

        using var reassigned = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driver.DriverId}",
            dispatcher,
            new { vehicleId = replacement },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
    }

    [Fact]
    public async Task A_window_bound_sent_at_another_offset_is_stored_as_the_same_instant()
    {
        // Npgsql only writes a zero-offset DateTimeOffset to timestamptz, so other offsets are converted.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var sent = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(3));

        using var created = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/deliveries",
            dispatcher,
            DeliveryApi.NewDelivery(windowLatestAt: sent),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var echoed = (await FleetApi.DataAsync(created, cancellationToken))
            .GetProperty("windowLatestAt")
            .GetDateTimeOffset();

        Assert.Equal(TimeSpan.Zero, echoed.Offset);
        Assert.Equal(sent.ToUniversalTime(), echoed);
    }

    [Fact]
    public async Task A_driver_holding_no_vehicle_takes_no_capacity_check()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        using var created = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/deliveries",
            dispatcher,
            DeliveryApi.NewDelivery(weight: 9000m, driverId: driver.DriverId),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
    }

    [Theory]
    [InlineData("packageWeightKg")]
    [InlineData("packageDetails")]
    [InlineData("windowLatestAt")]
    [InlineData("pickup.latitude")]
    public async Task A_value_the_row_may_not_hold_is_refused_before_any_query_naming_the_field(
        string field)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        object body = field switch
        {
            "packageWeightKg" => Malformed(weight: 0m),
            "packageDetails" => Malformed(details: string.Empty),
            "windowLatestAt" => Malformed(
                earliest: new DateTimeOffset(2026, 9, 8, 12, 0, 0, TimeSpan.Zero),
                latest: new DateTimeOffset(2026, 9, 8, 10, 0, 0, TimeSpan.Zero)),

            // Latitude 91 would be a 500 if MapLocation were bound directly: its constructor throws.
            _ => Malformed(latitude: 91),
        };

        using var refused = await FleetApi.SendAsync(
            client, HttpMethod.Post, "/api/deliveries", dispatcher, body, cancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

        var error = (await FleetApi.ReadAsync(refused, cancellationToken)).GetProperty("error");

        Assert.Equal(nameof(ErrorCode.COMMON_VALIDATION_FAILED), error.GetProperty("code").GetString());

        var fields = error.GetProperty("fields")
            .EnumerateObject()
            .Select(property => property.Name)
            .ToArray();

        Assert.Contains(field, fields);

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task A_driver_and_a_client_may_not_open_a_delivery()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        foreach (var token in new[] { driver.Token, requester.Token })
        {
            using var refused = await FleetApi.SendAsync(
                client,
                HttpMethod.Post,
                "/api/deliveries",
                token,
                DeliveryApi.NewDelivery(),
                cancellationToken);

            await FleetApi.AssertFailureAsync(
                refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        await AssertNoDeliveriesAsync(factory, cancellationToken);
    }

    [Fact]
    public async Task The_list_answers_every_delivery_newest_first()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var first = await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);
        var second = await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);
        var third = await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using var listed = await FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/deliveries", dispatcher, body: null, cancellationToken);

        var ids = (await FleetApi.ItemsAsync(listed, cancellationToken))
            .EnumerateArray()
            .Select(row => row.GetProperty("id").GetInt32())
            .ToArray();

        Assert.Equal(new[] { third, second, first }, ids);
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    [InlineData("?offset=-1")]
    public async Task A_page_outside_the_bounds_is_refused_before_any_query(string query)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using var refused = await FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/deliveries" + query, dispatcher, body: null, cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.UnprocessableEntity,
            ErrorCode.COMMON_VALIDATION_FAILED,
            cancellationToken);
    }

    [Fact]
    public async Task An_admin_reads_one_delivery_and_a_driver_is_refused_the_detail_endpoint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(driverId: driver.DriverId), cancellationToken);

        using (var fetched = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Get,
                   $"/api/deliveries/{deliveryId}",
                   admin,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);

            var data = await FleetApi.DataAsync(fetched, cancellationToken);

            Assert.Equal(deliveryId, data.GetProperty("id").GetInt32());
        }

        using var refused = await FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            $"/api/deliveries/{deliveryId}",
            driver.Token,
            body: null,
            cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
    }

    [Fact]
    public async Task An_id_with_no_row_is_not_found_on_every_verb()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        // The admin, so the delete arm is refused for the missing row rather than for the caller.
        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        foreach (var (method, body) in new (HttpMethod Method, object? Body)[]
                 {
                     (HttpMethod.Get, null),
                     (HttpMethod.Put, new { packageWeightKg = 5m }),
                     (HttpMethod.Delete, null),
                 })
        {
            using var response = await FleetApi.SendAsync(
                client, method, "/api/deliveries/999999", admin, body, cancellationToken);

            await FleetApi.AssertFailureAsync(
                response, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }
    }

    [Fact]
    public async Task Overdue_is_derived_from_the_injected_clock_and_stored_nowhere()
    {
        // The clock moves, not the row: proves the flag is derived, not stored.
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new FixedTimeProvider(DateTimeOffset.UtcNow);

        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            useProbeAuthentication: false,
            clock);

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var deadline = clock.Now.AddHours(1);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(windowLatestAt: deadline),
            cancellationToken);

        Assert.False(await IsOverdueAsync(client, dispatcher, deliveryId, cancellationToken));

        clock.Now = clock.Now.AddHours(2);

        Assert.True(await IsOverdueAsync(client, dispatcher, deliveryId, cancellationToken));

        await using (var delivered = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            var stored = await delivered.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken);

            Seed.Advance(stored, DeliveryStatus.Delivered);

            await delivered.SaveChangesAsync(cancellationToken);
        }

        Assert.False(await IsOverdueAsync(client, dispatcher, deliveryId, cancellationToken));

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var columns = context.Model
            .FindEntityType(typeof(Delivery))!
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();

        Assert.DoesNotContain(columns, name => name.Contains("Overdue", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_driver_and_a_client_may_not_change_a_delivery()
    {
        // GuardCoverageTests only proves some guard member is called, so RequireRole here is pinned by this test.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        // The driver's own delivery: a scope check would wave it through.
        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(
                weight: 12.5m,
                driverId: driver.DriverId,
                clientId: requester.ClientId),
            cancellationToken);

        foreach (var token in new[] { driver.Token, requester.Token })
        {
            using var refused = await FleetApi.SendAsync(
                client,
                HttpMethod.Put,
                $"/api/deliveries/{deliveryId}",
                token,
                new { packageWeightKg = 999m },
                cancellationToken);

            await FleetApi.AssertFailureAsync(
                refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Equal(
            12.5m,
            (await context.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken))
                .PackageWeightKg);
    }

    [Fact]
    public async Task An_update_naming_one_field_leaves_every_other_column_alone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var deadline = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(
                driverId: driver.DriverId,
                clientId: requester.ClientId,
                notes: "Подзвонити",
                windowLatestAt: deadline),
            cancellationToken);

        using var updated = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/deliveries/{deliveryId}",
            dispatcher,
            new { packageWeightKg = 33.25m },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var data = await FleetApi.DataAsync(updated, cancellationToken);

        Assert.Equal(33.25m, data.GetProperty("packageWeightKg").GetDecimal());
        Assert.Equal("Одна палета", data.GetProperty("packageDetails").GetString());
        Assert.Equal("Подзвонити", data.GetProperty("deliveryNotes").GetString());
        Assert.Equal(deadline, data.GetProperty("windowLatestAt").GetDateTimeOffset());
        Assert.Equal(driver.DriverId, data.GetProperty("driver").GetProperty("id").GetInt32());
        Assert.Equal(requester.ClientId, data.GetProperty("client").GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task An_explicit_null_driver_unassigns_and_an_absent_one_leaves_the_assignment_alone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(driverId: driver.DriverId), cancellationToken);

        using (var untouched = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new { packageWeightKg = 14m },
                   cancellationToken))
        {
            var data = await FleetApi.DataAsync(untouched, cancellationToken);

            Assert.Equal(driver.DriverId, data.GetProperty("driver").GetProperty("id").GetInt32());
        }

        using (var released = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new { driverId = (int?)null },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, released.StatusCode);

            var data = await FleetApi.DataAsync(released, cancellationToken);

            Assert.Equal(JsonValueKind.Null, data.GetProperty("driver").ValueKind);
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Equal(
            1,
            await context.Deliveries.CountAsync(
                row => row.Id == deliveryId && row.DriverId == null,
                cancellationToken));
    }

    [Fact]
    public async Task Raising_the_weight_past_the_assigned_vehicle_is_refused_and_nothing_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcher, 1000m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(weight: 500m, driverId: driver.DriverId),
            cancellationToken);

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new { packageWeightKg = 1500m },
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

        Assert.Equal(
            1,
            await context.Deliveries.CountAsync(
                row => row.Id == deliveryId && row.PackageWeightKg == 500m,
                cancellationToken));
    }

    [Fact]
    public async Task Moving_a_location_updates_the_delivery_row_and_drops_the_address_it_cached()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        // No geocoder runs in this host, so both addresses are seeded; seeding one would let a
        // reset-everything implementation pass.
        await using (var seeded = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            var stored = await seeded.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken);

            stored.PickupLocation = new DriveTrack.Domain.Common.Location(
                stored.PickupLocation.Latitude,
                stored.PickupLocation.Longitude,
                "Київ, Хрещатик",
                Seed.Instant);

            stored.DropoffLocation = new DriveTrack.Domain.Common.Location(
                stored.DropoffLocation.Latitude,
                stored.DropoffLocation.Longitude,
                "Львів, площа Ринок",
                Seed.Instant);

            await seeded.SaveChangesAsync(cancellationToken);
        }

        using (var moved = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new { dropoff = new { latitude = 46.4825, longitude = 30.7233 } },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);

            var data = await FleetApi.DataAsync(moved, cancellationToken);
            var dropoff = data.GetProperty("dropoff");

            Assert.Equal(46.4825, dropoff.GetProperty("point").GetProperty("latitude").GetDouble());
            Assert.Equal(JsonValueKind.Null, dropoff.GetProperty("address").ValueKind);

            Assert.Equal(
                "Київ, Хрещатик",
                data.GetProperty("pickup").GetProperty("address").GetString());
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Equal(1, await context.Deliveries.CountAsync(cancellationToken));
    }

    [Fact]
    public async Task Swapping_a_driver_onto_a_smaller_vehicle_is_refused_and_removing_it_is_not()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var large = await DeliveryApi.VehicleAsync(client, dispatcher, 2000m, cancellationToken);
        var small = await DeliveryApi.VehicleAsync(client, dispatcher, 1200m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, large, cancellationToken);

        await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(weight: 1500m, driverId: driver.DriverId),
            cancellationToken);

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/drivers/{driver.DriverId}",
                   dispatcher,
                   new { vehicleId = small },
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY,
                cancellationToken);
        }

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            Assert.Equal(
                1,
                await context.Drivers.CountAsync(
                    row => row.Id == new DriverId(driver.DriverId) && row.VehicleId == large,
                    cancellationToken));
        }

        using var cleared = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driver.DriverId}",
            dispatcher,
            new { vehicleId = (int?)null },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
    }

    [Fact]
    public async Task Lowering_the_capacity_of_a_held_vehicle_below_its_load_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcher, 2000m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId, cancellationToken);

        await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(weight: 1500m, driverId: driver.DriverId),
            cancellationToken);

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/vehicles/{vehicleId}",
                   dispatcher,
                   new { capacityKg = 1000m },
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY,
                cancellationToken);
        }

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            Assert.Equal(
                1,
                await context.Vehicles.CountAsync(
                    row => row.Id == vehicleId && row.CapacityKg == 2000m,
                    cancellationToken));
        }

        using var allowed = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/vehicles/{vehicleId}",
            dispatcher,
            new { capacityKg = 1600m },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending, HttpStatusCode.Conflict)]
    [InlineData(DeliveryStatus.InTransit, HttpStatusCode.Conflict)]
    [InlineData(DeliveryStatus.Delivered, HttpStatusCode.OK)]
    [InlineData(DeliveryStatus.Failed, HttpStatusCode.OK)]
    public async Task Only_a_parcel_still_to_be_carried_blocks_the_fleet(
        DeliveryStatus status,
        HttpStatusCode expected)
    {
        // Both halves of the status set: delivered parcels stop blocking, pending ones keep blocking.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var large = await DeliveryApi.VehicleAsync(client, dispatcher, 2000m, cancellationToken);
        var small = await DeliveryApi.VehicleAsync(client, dispatcher, 1200m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, large, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(weight: 1500m, driverId: driver.DriverId),
            cancellationToken);

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            var stored = await context.Deliveries.SingleAsync(row => row.Id == deliveryId, cancellationToken);

            Seed.Advance(stored, status);

            await context.SaveChangesAsync(cancellationToken);
        }

        using var reassigned = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driver.DriverId}",
            dispatcher,
            new { vehicleId = small },
            cancellationToken);

        Assert.Equal(expected, reassigned.StatusCode);

        var held = expected == HttpStatusCode.OK ? small : large;

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            Assert.Equal(
                1,
                await context.Drivers.CountAsync(
                    row => row.Id == new DriverId(driver.DriverId) && row.VehicleId == held,
                    cancellationToken));
        }
    }

    [Fact]
    public async Task An_admin_deletes_a_delivery_and_all_four_dependents_go_with_it()
    {
        // Through the endpoint: a tracked timeline entry would make EF issue its own DELETE, which the
        // append-only trigger refuses.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var requester = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: requester.ClientId),
            cancellationToken);

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            var user = await Seed.UserAsync(context, cancellationToken);

            context.TimelineEntries.Add(Seed.NewTimelineEntry(deliveryId, new UserId(user.Id)));

            var proof = new ProofOfDelivery
            {
                DeliveryId = deliveryId,
                RecipientName = "Отримувач",
                CaptureLocation = Seed.Location(),
                CapturedAt = Seed.Instant,
                CapturedByUserId = new UserId(user.Id),
            };
            proof.Assets.Add(new ProofAsset
            {
                Kind = ProofAssetKind.Signature,
                StorageKey = "proof/1/signature",
                ContentType = "image/png",
            });
            context.ProofOfDeliveries.Add(proof);

            context.Reviews.Add(new Review
            {
                DeliveryId = deliveryId,
                ClientId = new ClientId(requester.ClientId),
                Rating = 4,
                Text = "Добре.",
                CreatedAt = Seed.Instant,
            });

            context.NotificationAttempts.Add(new NotificationAttempt
            {
                DeliveryId = deliveryId,
                Kind = NotificationKind.StatusChange,
                Recipient = "someone@drivetrack.test",
                AttemptedAt = Seed.Instant,
                Outcome = NotificationOutcome.Failed,
                Error = "SMTP timeout",
            });

            await context.SaveChangesAsync(cancellationToken);
        }

        using (var deleted = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Delete,
                   $"/api/deliveries/{deliveryId}",
                   admin,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);

            Assert.True((await FleetApi.ReadAsync(deleted, cancellationToken))
                .GetProperty("success")
                .GetBoolean());
        }

        await using var after = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Equal(0, await after.Deliveries.CountAsync(cancellationToken));
        Assert.Equal(0, await after.TimelineEntries.CountAsync(cancellationToken));
        Assert.Equal(0, await after.ProofOfDeliveries.CountAsync(cancellationToken));
        Assert.Equal(0, await after.Reviews.CountAsync(cancellationToken));
        Assert.Equal(0, await after.NotificationAttempts.CountAsync(cancellationToken));
    }

    [Fact]
    public async Task A_dispatcher_may_not_delete_a_delivery_and_the_row_survives()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Delete,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   body: null,
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Equal(1, await context.Deliveries.CountAsync(row => row.Id == deliveryId, cancellationToken));
    }

    private static object Malformed(
        decimal weight = 12.5m,
        string? details = "Одна палета",
        double latitude = 50.4501,
        DateTimeOffset? earliest = null,
        DateTimeOffset? latest = null) =>
        new
        {
            pickup = new { latitude, longitude = 30.5234 },
            dropoff = new { latitude = 49.8397, longitude = 24.0297 },
            packageDetails = details,
            packageWeightKg = weight,
            windowEarliestAt = earliest,
            windowLatestAt = latest,
        };

    private static async Task<bool> IsOverdueAsync(
        HttpClient client,
        string token,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client, HttpMethod.Get, $"/api/deliveries/{deliveryId}", token, body: null, cancellationToken);

        return (await FleetApi.DataAsync(response, cancellationToken))
            .GetProperty("isOverdue")
            .GetBoolean();
    }

    private static async Task AssertNoDeliveriesAsync(
        ApiFactory factory,
        CancellationToken cancellationToken)
    {
        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.Equal(0, await context.Deliveries.CountAsync(cancellationToken));
    }
}
