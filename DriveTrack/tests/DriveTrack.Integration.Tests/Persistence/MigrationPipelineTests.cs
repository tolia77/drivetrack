using DriveTrack.Infrastructure.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DriveTrack.Integration.Tests.Persistence;

public class MigrationPipelineTests(PostgresFixture postgres)
{
    private const string UnreachableConnectionString =
        "Host=127.0.0.1;Port=1;Database=drivetrack;Username=drivetrack;Password=none;" +
        "Timeout=2;Command Timeout=2";

    [Fact]
    public async Task Cold_start_migrates_a_fresh_database_and_leaves_nothing_pending()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var database = await TestDatabase.CreateAsync(
            postgres.ConnectionString, cancellationToken, migrate: false);

        await database.Migrator.MigrateAsync(cancellationToken);

        await using var context = await database.CreateContextAsync(cancellationToken);

        var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken);
        var pending = await context.Database.GetPendingMigrationsAsync(cancellationToken);

        Assert.NotEmpty(applied);
        Assert.Empty(pending);

        Assert.False(context.Database.HasPendingModelChanges());

        Assert.True(await TestDatabase.TableExistsAsync(
            database.ConnectionString, "__EFMigrationsHistory", cancellationToken));
    }

    [Fact]
    public async Task Warm_start_applies_nothing_and_throws_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var database = await TestDatabase.CreateAsync(
            postgres.ConnectionString, cancellationToken);

        string[] firstRun;
        await using (var afterFirst = await database.CreateContextAsync(cancellationToken))
        {
            firstRun = (await afterFirst.Database.GetAppliedMigrationsAsync(cancellationToken))
                .ToArray();
        }

        await database.Migrator.MigrateAsync(cancellationToken);

        await using var afterSecond = await database.CreateContextAsync(cancellationToken);

        var secondRun = (await afterSecond.Database.GetAppliedMigrationsAsync(cancellationToken))
            .ToArray();

        Assert.Equal(firstRun, secondRun);
        Assert.Empty(await afterSecond.Database.GetPendingMigrationsAsync(cancellationToken));
    }

    [Fact]
    public async Task The_licence_number_migration_normalizes_existing_rows()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var database = await TestDatabase.CreateAsync(
            postgres.ConnectionString, cancellationToken, migrate: false);

        await MigrateToAsync(database, BeforeUniqueLicenseNumber, cancellationToken);
        await InsertDriversAsync(database, ["  ab123 "], cancellationToken);

        await MigrateToAsync(database, target: null, cancellationToken);

        Assert.Equal(
            "AB123",
            await database.ScalarAsync("SELECT license_number FROM drivers", cancellationToken));
    }

    [Fact]
    public async Task The_licence_number_migration_fails_rather_than_merging_rows_that_collide_once_normalized()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var database = await TestDatabase.CreateAsync(
            postgres.ConnectionString, cancellationToken, migrate: false);

        await MigrateToAsync(database, BeforeUniqueLicenseNumber, cancellationToken);
        await InsertDriversAsync(database, ["ab123", " AB123 "], cancellationToken);

        await Assert.ThrowsAnyAsync<NpgsqlException>(
            () => MigrateToAsync(database, target: null, cancellationToken));

        await using var context = await database.CreateContextAsync(cancellationToken);

        var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken);

        Assert.Equal(BeforeUniqueLicenseNumber, applied.Last());
    }

    [Fact]
    public async Task Unreachable_database_throws_rather_than_returning_as_if_migrated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var provider = TestDatabase.BuildProvider(UnreachableConnectionString);

        var migrator = provider.GetRequiredService<DatabaseMigrator>();

        await Assert.ThrowsAnyAsync<NpgsqlException>(
            () => migrator.MigrateAsync(cancellationToken));
    }

    private const string BeforeUniqueLicenseNumber = "20261115212332_DeliveryConcurrencyToken";

    private static async Task MigrateToAsync(
        TestDatabase database,
        string? target,
        CancellationToken cancellationToken)
    {
        await using var context = await database.CreateContextAsync(cancellationToken);

        await context.GetService<IMigrator>().MigrateAsync(target, cancellationToken);
    }

    // Raw SQL: the current model's write path normalizes, and these rows must predate it.
    private static async Task InsertDriversAsync(
        TestDatabase database,
        string[] licenseNumbers,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < licenseNumbers.Length; i++)
        {
            await database.ExecuteAsync(
                $$"""
                WITH account AS (
                    INSERT INTO asp_net_users (
                        first_name, last_name, user_name, normalized_user_name, email, normalized_email,
                        email_confirmed, security_stamp, phone_number_confirmed, two_factor_enabled,
                        lockout_enabled, access_failed_count)
                    VALUES ('Test', 'Driver', 'legacy-{{i}}', 'LEGACY-{{i}}', 'legacy-{{i}}@drivetrack.test',
                        'LEGACY-{{i}}@DRIVETRACK.TEST', false, 'stamp', false, false, false, 0)
                    RETURNING id)
                INSERT INTO drivers (user_id, license_number)
                SELECT id, '{{licenseNumbers[i]}}' FROM account
                """,
                cancellationToken);
        }
    }
}
