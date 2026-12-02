using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using DriveTrack.Domain.Vehicles;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;
using ValidationException = DriveTrack.Application.Common.Errors.ValidationException;

namespace DriveTrack.Integration.Tests.Persistence;

public class ConstraintTranslationTests(PostgresFixture postgres)
{
    private const string TranslatorPath =
        "DriveTrack.Infrastructure/Persistence/PostgresConstraintTranslator.cs";

    [Fact]
    public async Task A_unique_violation_becomes_a_conflict()
    {
        // SQLSTATE 23505: two reviews for one delivery.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (deliveryId, clientId) = await SeedDeliveryAsync(database, cancellationToken);

        await using (var first = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            first.Reviews.Add(NewReview(deliveryId, clientId, rating: 5));
            await first.CommitAsync(cancellationToken);
        }

        await using var second = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        second.Reviews.Add(NewReview(deliveryId, clientId, rating: 4));

        var failure = await Assert.ThrowsAsync<ConflictException>(
            () => second.CommitAsync(cancellationToken));

        Assert.Equal(ErrorCode.PERSISTENCE_UNIQUE_VIOLATION, failure.Code);

        Assert.IsType<DbUpdateException>(failure.InnerException);
    }

    [Fact]
    public async Task A_second_proof_for_one_delivery_becomes_the_capability_s_own_conflict()
    {
        // The proof index is translated by name, so a capture that loses the race gets the same code as one
        // refused by the service's re-check.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (deliveryId, _) = await SeedDeliveryAsync(database, cancellationToken);

        await using (var first = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            first.ProofOfDeliveries.Add(NewProof(deliveryId));
            await first.CommitAsync(cancellationToken);
        }

        await using var second = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        second.ProofOfDeliveries.Add(NewProof(deliveryId));

        var failure = await Assert.ThrowsAsync<ConflictException>(
            () => second.CommitAsync(cancellationToken));

        Assert.Equal(ErrorCode.DELIVERY_PROOF_ALREADY_CAPTURED, failure.Code);

        Assert.IsType<DbUpdateException>(failure.InnerException);
        Assert.Contains("ix_proof_of_deliveries_delivery_id", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_driver_insert_that_loses_the_licence_number_race_gets_the_fleet_conflict()
    {
        // Both inserts skip the service's pre-check, as two concurrent requests that each passed it would.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        UserId firstUser;
        UserId secondUser;

        await using (var context = await database.CreateContextAsync(cancellationToken))
        {
            firstUser = new UserId((await Seed.UserAsync(context, cancellationToken)).Id);
            secondUser = new UserId((await Seed.UserAsync(context, cancellationToken)).Id);
        }

        await using (var first = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            first.Drivers.Add(new Driver { UserId = firstUser, LicenseNumber = "AB123456" });
            await first.CommitAsync(cancellationToken);
        }

        await using var second = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        second.Drivers.Add(new Driver { UserId = secondUser, LicenseNumber = "AB123456" });

        var failure = await Assert.ThrowsAsync<ConflictException>(
            () => second.CommitAsync(cancellationToken));

        Assert.Equal(ErrorCode.FLEET_LICENSE_NUMBER_IN_USE, failure.Code);

        Assert.IsType<DbUpdateException>(failure.InnerException);
        Assert.Contains("ix_drivers_license_number", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_vehicle_insert_that_loses_the_plate_race_gets_the_fleet_conflict()
    {
        // Both inserts skip the service's pre-check, as two concurrent requests that each passed it would.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        await using (var first = await database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            first.Vehicles.Add(NewVehicle("AA1234BB"));
            await first.CommitAsync(cancellationToken);
        }

        await using var second = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        second.Vehicles.Add(NewVehicle("AA1234BB"));

        var failure = await Assert.ThrowsAsync<ConflictException>(
            () => second.CommitAsync(cancellationToken));

        Assert.Equal(ErrorCode.FLEET_LICENSE_PLATE_IN_USE, failure.Code);

        Assert.IsType<DbUpdateException>(failure.InnerException);
        Assert.Contains("ix_vehicles_license_plate", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_check_violation_becomes_a_validation_failure()
    {
        // SQLSTATE 23514 maps to 422, whichever of the validator or the database catches it.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (deliveryId, clientId) = await SeedDeliveryAsync(database, cancellationToken);

        await using var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        unitOfWork.Reviews.Add(NewReview(deliveryId, clientId, rating: 6));

        var failure = await Assert.ThrowsAsync<ValidationException>(
            () => unitOfWork.CommitAsync(cancellationToken));

        Assert.Equal(ErrorCode.PERSISTENCE_CHECK_VIOLATION, failure.Code);
        Assert.IsType<DbUpdateException>(failure.InnerException);
    }

    [Fact]
    public async Task Any_other_database_failure_is_rethrown_unchanged()
    {
        // A foreign-key violation (23503) is a defect, not a caller error, so it stays a 500.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        await using var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        unitOfWork.Reviews.Add(NewReview(deliveryId: 987_654, new ClientId(987_654), rating: 3));

        var failure = await Assert.ThrowsAsync<DbUpdateException>(
            () => unitOfWork.CommitAsync(cancellationToken));

        Assert.IsNotAssignableFrom<DriveTrackException>(failure);

        var postgresFailure = await PostgresFailure.CapturedAsync(() => Task.FromException(failure));

        Assert.Equal("23503", postgresFailure.SqlState);
    }

    [Fact]
    public void PostgresException_is_named_in_exactly_one_source_file()
    {
        var root = RepositoryLayout.Source.FullName;

        var offenders = Directory
            .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path, root))
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(relative => !relative.Equals(TranslatorPath, StringComparison.Ordinal))
            .Where(relative => File.ReadLines(Path.Combine(root, relative)).Any(NamesPostgresException))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_translator_is_where_the_scan_says_it_is()
    {
        // A moved translator would make the scan above vacuously true.
        Assert.True(File.Exists(Path.Combine(RepositoryLayout.Source.FullName, TranslatorPath)));
    }

    // Comment lines are skipped, as in PersistenceContractTests' ambient-clock scan.
    private static bool NamesPostgresException(string line)
    {
        var code = line.TrimStart();

        if (code.StartsWith("//", StringComparison.Ordinal)
            || code.StartsWith("*", StringComparison.Ordinal)
            || code.StartsWith("///", StringComparison.Ordinal))
        {
            return false;
        }

        return code.Contains("PostgresException", StringComparison.Ordinal);
    }

    private static async Task<(int DeliveryId, ClientId ClientId)> SeedDeliveryAsync(
        TestDatabase database,
        CancellationToken cancellationToken)
    {
        await using var context = await database.CreateContextAsync(cancellationToken);

        var client = await Seed.ClientAsync(context, cancellationToken);
        var delivery = await Seed.DeliveryAsync(context, cancellationToken, client.Id);

        return (delivery.Id, client.Id);
    }

    private static ProofOfDelivery NewProof(int deliveryId) => new()
    {
        DeliveryId = deliveryId,
        RecipientName = "Translation probe",
        CaptureLocation = new Location(50.4501, 30.5234, Address: null, AddressResolvedAt: null),
        CapturedAt = Seed.Instant,
    };

    private static Vehicle NewVehicle(string licensePlate) => new()
    {
        Model = "Translation probe",
        LicensePlate = licensePlate,
        CapacityKg = 1200m,
        Mileage = 0,
        NextMaintenanceDate = new DateOnly(2026, 12, 1),
    };

    private static Review NewReview(int deliveryId, ClientId clientId, int rating) => new()
    {
        DeliveryId = deliveryId,
        ClientId = clientId,
        Rating = rating,
        Text = "Translation probe",
        CreatedAt = Seed.Instant,
    };

    private static bool IsBuildOutput(string path, string root)
    {
        var segments = Path.GetRelativePath(root, path)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return segments.Any(segment =>
            segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            segment.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }
}
