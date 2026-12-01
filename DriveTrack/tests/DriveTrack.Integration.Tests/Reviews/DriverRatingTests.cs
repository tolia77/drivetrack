using System.Text.Json;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Reviews;

public class DriverRatingTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_drivers_rating_is_the_mean_of_every_review_of_their_deliveries()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driverId = await ReviewedAsync(client, dispatcher, cancellationToken, 5, 4, 3);

        var row = await DriverAsync(client, dispatcher, driverId, cancellationToken);

        Assert.Equal(4d, row.GetProperty("rating").GetDouble());
        Assert.Equal(3, row.GetProperty("reviewCount").GetInt32());
    }

    [Fact]
    public async Task A_mean_that_is_not_a_whole_number_reaches_the_roster_unrounded()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driverId = await ReviewedAsync(client, dispatcher, cancellationToken, 5, 4);

        var row = await DriverAsync(client, dispatcher, driverId, cancellationToken);

        Assert.Equal(4.5d, row.GetProperty("rating").GetDouble());
        Assert.Equal(2, row.GetProperty("reviewCount").GetInt32());
    }

    [Fact]
    public async Task Every_way_of_reading_one_driver_carries_the_same_standing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driverId = await ReviewedAsync(client, dispatcher, cancellationToken, 5, 4, 3);

        // Started by dispatch: the guard lets dispatch put anybody on duty, and the driver's token is not at hand.
        await ShiftApi.StartedAsync(client, dispatcher, driverId, cancellationToken);

        var roster = await DriverAsync(client, dispatcher, driverId, cancellationToken);

        Assert.True(roster.GetProperty("onDuty").GetBoolean());

        using (var one = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Get,
                   "/api/drivers/" + driverId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                   dispatcher,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, one.StatusCode);

            var payload = await FleetApi.DataAsync(one, cancellationToken);

            Assert.Equal(roster.GetProperty("rating").GetDouble(), payload.GetProperty("rating").GetDouble());
            Assert.Equal(
                roster.GetProperty("reviewCount").GetInt32(),
                payload.GetProperty("reviewCount").GetInt32());
            Assert.Equal(
                roster.GetProperty("onDuty").GetBoolean(),
                payload.GetProperty("onDuty").GetBoolean());
        }

        using (var edited = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   "/api/drivers/" + driverId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                   dispatcher,
                   new { licenseNumber = "ВІ999888" },
                   cancellationToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, edited.StatusCode);

            var payload = await FleetApi.DataAsync(edited, cancellationToken);

            Assert.Equal("ВІ999888", payload.GetProperty("licenseNumber").GetString());
            Assert.Equal(4d, payload.GetProperty("rating").GetDouble());
            Assert.Equal(3, payload.GetProperty("reviewCount").GetInt32());

            Assert.True(payload.GetProperty("onDuty").GetBoolean());
        }
    }

    [Fact]
    public async Task A_driver_nobody_has_reviewed_has_no_rating_rather_than_a_zero()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var row = await DriverAsync(client, dispatcher, driver.DriverId, cancellationToken);

        Assert.Equal(JsonValueKind.Null, row.GetProperty("rating").ValueKind);
        Assert.Equal(0, row.GetProperty("reviewCount").GetInt32());
    }

    [Fact]
    public async Task A_driver_who_carried_an_unreviewed_delivery_still_has_no_rating()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        var row = await DriverAsync(client, dispatcher, carried.Driver.DriverId, cancellationToken);

        Assert.Equal(JsonValueKind.Null, row.GetProperty("rating").ValueKind);
        Assert.Equal(0, row.GetProperty("reviewCount").GetInt32());
    }

    [Fact]
    public async Task One_drivers_reviews_do_not_reach_another_drivers_rating()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var praised = await ReviewedAsync(client, dispatcher, cancellationToken, 5, 5);
        var criticized = await ReviewedAsync(client, dispatcher, cancellationToken, 1, 1);

        var first = await DriverAsync(client, dispatcher, praised, cancellationToken);
        var second = await DriverAsync(client, dispatcher, criticized, cancellationToken);

        Assert.Equal(5d, first.GetProperty("rating").GetDouble());
        Assert.Equal(2, first.GetProperty("reviewCount").GetInt32());

        Assert.Equal(1d, second.GetProperty("rating").GetDouble());
        Assert.Equal(2, second.GetProperty("reviewCount").GetInt32());
    }

    [Fact]
    public async Task The_rating_follows_the_reviews_rather_than_being_stored_beside_them()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var admin = await FleetApi.TokenAsync(
            factory, client, UserRole.Admin, cancellationToken);

        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);
        var reviewId = await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 1, cancellationToken);

        var afterWrite = await DriverAsync(client, dispatcher, carried.Driver.DriverId, cancellationToken);

        Assert.Equal(1d, afterWrite.GetProperty("rating").GetDouble());

        using (var edited = await ReviewApi.EditAsync(
                   client, carried.Client.Token, reviewId, 5, "передумав", cancellationToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, edited.StatusCode);
        }

        var afterEdit = await DriverAsync(client, dispatcher, carried.Driver.DriverId, cancellationToken);

        Assert.Equal(5d, afterEdit.GetProperty("rating").GetDouble());

        using (var deleted = await ReviewApi.DeleteAsync(client, admin, reviewId, cancellationToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var afterDelete = await DriverAsync(client, dispatcher, carried.Driver.DriverId, cancellationToken);

        Assert.Equal(JsonValueKind.Null, afterDelete.GetProperty("rating").ValueKind);
        Assert.Equal(0, afterDelete.GetProperty("reviewCount").GetInt32());
    }

    [Fact]
    public async Task Deleting_a_reviewed_delivery_takes_its_review_out_of_the_drivers_standing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcher, 1_200m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId, cancellationToken);

        var kept = await ReviewedDeliveryAsync(client, dispatcher, driver, 5, cancellationToken);
        var removed = await ReviewedDeliveryAsync(client, dispatcher, driver, 1, cancellationToken);

        var before = await DriverAsync(client, dispatcher, driver.DriverId, cancellationToken);

        Assert.Equal(3d, before.GetProperty("rating").GetDouble());
        Assert.Equal(2, before.GetProperty("reviewCount").GetInt32());

        using (var deleted = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Delete,
                   "/api/deliveries/" + removed.ToString(System.Globalization.CultureInfo.InvariantCulture),
                   admin,
                   body: null,
                   cancellationToken))
        {
            // 200, not 204: the delivery route answers an envelope with a null payload.
            Assert.Equal(System.Net.HttpStatusCode.OK, deleted.StatusCode);
        }

        var after = await DriverAsync(client, dispatcher, driver.DriverId, cancellationToken);

        Assert.Equal(5d, after.GetProperty("rating").GetDouble());
        Assert.Equal(1, after.GetProperty("reviewCount").GetInt32());

        var remaining = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Equal(kept, Assert.Single(remaining).GetProperty("deliveryId").GetInt32());
    }

    [Fact]
    public async Task Deleting_a_driver_takes_their_reviews_out_of_every_standing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcher, 1_200m, cancellationToken);
        var leaving = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId, cancellationToken);
        var orphaned = await ReviewedDeliveryAsync(client, dispatcher, leaving, 1, cancellationToken);

        var stays = await ReviewedAsync(client, dispatcher, cancellationToken, 5);

        Assert.Equal(
            1d,
            (await DriverAsync(client, dispatcher, leaving.DriverId, cancellationToken))
                .GetProperty("rating")
                .GetDouble());

        using (var deleted = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Delete,
                   "/api/drivers/" + leaving.DriverId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                   dispatcher,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, deleted.StatusCode);
        }

        var roster = await ReviewApi.DriverRosterAsync(client, dispatcher, cancellationToken);

        Assert.DoesNotContain(roster, row => row.GetProperty("id").GetInt32() == leaving.DriverId);

        var remaining = Assert.Single(roster, row => row.GetProperty("id").GetInt32() == stays);

        Assert.Equal(5d, remaining.GetProperty("rating").GetDouble());
        Assert.Equal(1, remaining.GetProperty("reviewCount").GetInt32());

        var reviews = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Equal(2, reviews.Length);

        var widowed = Assert.Single(
            reviews,
            row => row.GetProperty("deliveryId").GetInt32() == orphaned);

        Assert.Equal(JsonValueKind.Null, widowed.GetProperty("driver").ValueKind);
    }

    // One delivery per review, each from a different client: the schema allows one review per delivery.
    private static async Task<int> ReviewedAsync(
        HttpClient client,
        string dispatcherToken,
        CancellationToken cancellationToken,
        params int[] ratings)
    {
        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcherToken, 1_200m, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcherToken, vehicleId, cancellationToken);

        foreach (var rating in ratings)
        {
            await ReviewedDeliveryAsync(client, dispatcherToken, driver, rating, cancellationToken);
        }

        return driver.DriverId;
    }

    private static async Task<int> ReviewedDeliveryAsync(
        HttpClient client,
        string dispatcherToken,
        DeliveryApi.DriverCaller driver,
        int rating,
        CancellationToken cancellationToken)
    {
        var requester = await DeliveryApi.ClientAsync(client, dispatcherToken, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcherToken,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: requester.ClientId),
            cancellationToken);

        await AdvanceAsync(client, driver.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken);
        await AdvanceAsync(
            client, driver.Token, deliveryId, DeliveryStatus.Delivered, cancellationToken, "вручено");

        await ReviewApi.WrittenAsync(client, requester.Token, deliveryId, rating, cancellationToken);

        return deliveryId;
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

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<JsonElement> DriverAsync(
        HttpClient client,
        string dispatcherToken,
        int driverId,
        CancellationToken cancellationToken)
    {
        var roster = await ReviewApi.DriverRosterAsync(client, dispatcherToken, cancellationToken);

        return roster.Single(row => row.GetProperty("id").GetInt32() == driverId);
    }
}
