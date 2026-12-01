using System.Globalization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using DriveTrack.Domain.Vehicles;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Integration.Tests.Persistence;

public class UnitOfWorkTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_multi_step_write_lands_whole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        int userId;
        await using (var seedContext = await database.CreateContextAsync(cancellationToken))
        {
            var user = await Seed.UserAsync(seedContext, cancellationToken);
            userId = user.Id;
        }

        await using (var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            var vehicle = new Vehicle
            {
                Model = "Renault Master",
                LicensePlate = "AA0001AA",
                CapacityKg = 1200m,
                Mileage = 0,
                NextMaintenanceDate = null,
            };
            unitOfWork.Vehicles.Add(vehicle);

            var delivery = Seed.NewDelivery();
            unitOfWork.Deliveries.Add(delivery);

            await unitOfWork.CommitAsync(cancellationToken);

            // The timeline entry needs the delivery's key, so it is a second scope.
            await using var second = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
            second.TimelineEntries.Add(Seed.NewTimelineEntry(delivery.Id, new UserId(userId)));
            await second.CommitAsync(cancellationToken);
        }

        await using var context = await database.CreateContextAsync(cancellationToken);

        Assert.Equal(1, await context.Vehicles.CountAsync(cancellationToken));
        Assert.Equal(1, await context.Deliveries.CountAsync(cancellationToken));
        Assert.Equal(1, await context.TimelineEntries.CountAsync(cancellationToken));
    }

    [Fact]
    public async Task A_failure_part_way_through_leaves_nothing_behind()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        int deliveryId;
        ClientId clientId;

        await using (var seedContext = await database.CreateContextAsync(cancellationToken))
        {
            var client = await Seed.ClientAsync(seedContext, cancellationToken);
            clientId = client.Id;

            var delivery = await Seed.DeliveryAsync(seedContext, cancellationToken, client.Id);
            deliveryId = delivery.Id;
        }

        await using (var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            unitOfWork.Vehicles.Add(new Vehicle
            {
                Model = "Citroen Jumper",
                LicensePlate = "BB0002BB",
                CapacityKg = 900m,
                Mileage = 10,
                NextMaintenanceDate = null,
            });

            unitOfWork.Reviews.Add(new Review
            {
                DeliveryId = deliveryId,
                ClientId = clientId,
                Rating = 9,
                Text = "Out of range.",
                CreatedAt = Seed.Instant,
            });

            await Assert.ThrowsAnyAsync<Exception>(
                () => unitOfWork.CommitAsync(cancellationToken));
        }

        await using var context = await database.CreateContextAsync(cancellationToken);

        Assert.Equal(0, await context.Vehicles.CountAsync(cancellationToken));
        Assert.Equal(0, await context.Reviews.CountAsync(cancellationToken));
    }

    [Fact]
    public async Task Disposing_without_committing_persists_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        await using (var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            unitOfWork.Deliveries.Add(Seed.NewDelivery());

            // No CommitAsync: rollback must be the default, not something a catch block remembers.
        }

        await using var context = await database.CreateContextAsync(cancellationToken);

        Assert.Equal(0, await context.Deliveries.CountAsync(cancellationToken));
    }

    [Fact]
    public async Task A_second_commit_on_one_scope_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        await using var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);

        unitOfWork.Deliveries.Add(Seed.NewDelivery());
        await unitOfWork.CommitAsync(cancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => unitOfWork.CommitAsync(cancellationToken));
    }

    [Fact]
    public async Task Entries_written_in_one_transaction_come_back_in_the_order_they_were_appended()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        int deliveryId;
        int actorUserId;

        await using (var seedContext = await database.CreateContextAsync(cancellationToken))
        {
            var user = await Seed.UserAsync(seedContext, cancellationToken);
            var delivery = await Seed.DeliveryAsync(seedContext, cancellationToken);
            deliveryId = delivery.Id;
            actorUserId = user.Id;
        }

        // Entries from one operation share an instant. Ids are assigned by hand with the higher one
        // written first, so only the ThenBy(Id) tie-break makes this pass.
        var instant = Seed.Instant.ToString("O", CultureInfo.InvariantCulture);
        await database.ExecuteAsync(
            $"""
             INSERT INTO timeline_entries
                 (id, delivery_id, actor_user_id, actor_display_name, actor_role, note, occurred_at)
             VALUES
                 (2, {deliveryId}, {actorUserId}, 'Test Person', 'dispatcher', 'Second', '{instant}'),
                 (1, {deliveryId}, {actorUserId}, 'Test Person', 'dispatcher', 'First', '{instant}');
             """,
            cancellationToken);

        await using var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);

        var entries = await unitOfWork.TimelineEntries.ListForDeliveryAsync(deliveryId, cancellationToken);

        Assert.Equal(2, entries.Count);
        Assert.Equal("First", entries[0].Note);
        Assert.Equal("Second", entries[1].Note);
    }

    [Fact]
    public async Task A_lost_update_leaves_as_a_conflict_rather_than_a_defect()
    {
        // DbUpdateConcurrencyException derives from DbUpdateException and carries no SQLSTATE, so it
        // needs its own arm in the translator or it leaves as a 500.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        int userId;

        await using (var seedContext = await database.CreateContextAsync(cancellationToken))
        {
            userId = (await Seed.UserAsync(seedContext, cancellationToken)).Id;
        }

        await using var stale = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);

        await stale.Users.UpdateNameAsync(new UserId(userId), "Перший", "Редактор", cancellationToken);

        await using (var winner = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            await winner.Users.SetPasswordAsync(new UserId(userId), "Winner-Passw0rd", cancellationToken);
            await winner.CommitAsync(cancellationToken);
        }

        var failure = await Assert.ThrowsAsync<ConflictException>(
            () => stale.CommitAsync(cancellationToken));

        Assert.Equal(ErrorCode.COMMON_CONFLICT, failure.Code);

        Assert.IsType<DbUpdateConcurrencyException>(failure.InnerException);

        await using var context = await database.CreateContextAsync(cancellationToken);
        var user = await context.Users.SingleAsync(candidate => candidate.Id == userId, cancellationToken);

        Assert.NotEqual("Перший", user.FirstName);
    }

    [Fact]
    public async Task A_typed_identity_survives_the_round_trip_through_its_repository()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        ClientId clientId;
        DriverId driverId;

        await using (var seedContext = await database.CreateContextAsync(cancellationToken))
        {
            clientId = (await Seed.ClientAsync(seedContext, cancellationToken)).Id;
            driverId = (await Seed.DriverAsync(seedContext, cancellationToken)).Id;
        }

        await using var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);

        // The only lookups comparing a value-converted key, so the only place a converter regression shows.
        var client = await unitOfWork.Clients.GetByIdAsync(clientId, cancellationToken);
        var driver = await unitOfWork.Drivers.GetByIdAsync(driverId, cancellationToken);

        Assert.NotNull(client);
        Assert.Equal(clientId, client.Id);

        Assert.NotNull(driver);
        Assert.Equal(driverId, driver.Id);

        Assert.Null(await unitOfWork.Clients.GetByIdAsync(
            new ClientId(clientId.Value + 1000), cancellationToken));
        Assert.Null(await unitOfWork.Drivers.GetByIdAsync(
            new DriverId(driverId.Value + 1000), cancellationToken));
    }

    [Fact]
    public async Task A_repository_result_is_materialized_and_outlives_the_scope()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        int deliveryId;
        int userId;

        await using (var seedContext = await database.CreateContextAsync(cancellationToken))
        {
            var user = await Seed.UserAsync(seedContext, cancellationToken);
            userId = user.Id;

            var delivery = await Seed.DeliveryAsync(seedContext, cancellationToken);
            deliveryId = delivery.Id;

            seedContext.TimelineEntries.Add(Seed.NewTimelineEntry(
                delivery.Id, new UserId(user.Id), note: "Picked up"));
            seedContext.TimelineEntries.Add(Seed.NewTimelineEntry(
                delivery.Id,
                new UserId(user.Id),
                previousStatus: DeliveryStatus.InTransit,
                newStatus: DeliveryStatus.Delivered,
                note: "Delivered",
                occurredAt: Seed.Instant.AddHours(2)));

            await seedContext.SaveChangesAsync(cancellationToken);
        }

        Delivery? delivery2;
        IReadOnlyList<TimelineEntry> entries;

        await using (var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            delivery2 = await unitOfWork.Deliveries.GetByIdAsync(deliveryId, cancellationToken);
            entries = await unitOfWork.TimelineEntries.ListForDeliveryAsync(deliveryId, cancellationToken);
        }

        // Still readable after the scope is gone, because nothing crossed the boundary holding a live context.
        Assert.NotNull(delivery2);
        Assert.Equal(deliveryId, delivery2.Id);
        Assert.Equal(50.4501, delivery2.PickupLocation.Latitude, 4);

        Assert.Equal(2, entries.Count);
        Assert.Equal("Picked up", entries[0].Note);
        Assert.Equal("Delivered", entries[1].Note);
        Assert.Equal(new UserId(userId), entries[0].ActorUserId);
    }
}
