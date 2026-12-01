using System.Globalization;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Accounts;

public class IdentitySeederTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_four_roles_and_the_admin_are_created_once()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        await database.Seeder.SeedAsync(cancellationToken);

        Assert.Equal(Enum.GetValues<UserRole>().Length, await CountAsync(database, "asp_net_roles", "TRUE", cancellationToken));

        foreach (var role in Enum.GetValues<UserRole>())
        {
            Assert.Equal(
                1L,
                await CountAsync(
                    database,
                    "asp_net_roles",
                    $"normalized_name = '{role.ToString().ToUpperInvariant()}'",
                    cancellationToken));
        }

        Assert.Equal(1L, await AdminCountAsync(database, cancellationToken));
    }

    [Fact]
    public async Task A_second_run_writes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        await database.Seeder.SeedAsync(cancellationToken);
        await database.Seeder.SeedAsync(cancellationToken);

        Assert.Equal(Enum.GetValues<UserRole>().Length, await CountAsync(database, "asp_net_roles", "TRUE", cancellationToken));
        Assert.Equal(1L, await AdminCountAsync(database, cancellationToken));
        Assert.Equal(1L, await CountAsync(database, "asp_net_users", "TRUE", cancellationToken));
    }

    [Theory]
    [InlineData("Admin:Email")]
    [InlineData("Admin:Password")]
    public async Task Blank_configuration_still_ensures_the_roles_and_skips_the_admin(string blankKey)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            migrate: true,
            settings: new Dictionary<string, string?>(StringComparer.Ordinal) { [blankKey] = "  " });

        await database.Seeder.SeedAsync(cancellationToken);

        Assert.Equal(Enum.GetValues<UserRole>().Length, await CountAsync(database, "asp_net_roles", "TRUE", cancellationToken));
        Assert.Equal(0L, await CountAsync(database, "asp_net_users", "TRUE", cancellationToken));
    }

    [Fact]
    public async Task A_password_the_policy_refuses_still_leaves_the_roles_seeded_and_does_not_throw()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            migrate: true,
            settings: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Admin:Password"] = "short",
            });

        await database.Seeder.SeedAsync(cancellationToken);

        Assert.Equal(
            Enum.GetValues<UserRole>().Length,
            await CountAsync(database, "asp_net_roles", "TRUE", cancellationToken));
        Assert.Equal(0L, await CountAsync(database, "asp_net_users", "TRUE", cancellationToken));
    }

    [Fact]
    public async Task The_schema_refuses_a_second_role_row_for_one_user()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        await database.Seeder.SeedAsync(cancellationToken);

        await using var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        var admin = await unitOfWork.Users.FindByEmailAsync(TestConfiguration.AdminEmail, cancellationToken);

        Assert.NotNull(admin);

        var userId = admin.Id.Value.ToString(CultureInfo.InvariantCulture);

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => database.ExecuteAsync(
            "INSERT INTO asp_net_user_roles (user_id, role_id) "
                + "SELECT " + userId + ", id FROM asp_net_roles "
                + "WHERE normalized_name = 'DISPATCHER'",
            cancellationToken));

        // 23505: unique violation on asp_net_user_roles.user_id.
        Assert.Contains("23505", failure.ToString(), StringComparison.Ordinal);

        Assert.Equal(
            1L,
            await CountAsync(database, "asp_net_user_roles", $"user_id = {userId}", cancellationToken));
    }

    [Fact]
    public async Task The_seeded_admin_holds_exactly_one_role_row()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        await database.Seeder.SeedAsync(cancellationToken);

        await using var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        var admin = await unitOfWork.Users.FindByEmailAsync(TestConfiguration.AdminEmail, cancellationToken);

        Assert.NotNull(admin);
        Assert.Equal(UserRole.Admin, admin.Role);
        Assert.Null(admin.DriverId);
        Assert.Null(admin.ClientId);
        Assert.True(await unitOfWork.Users.VerifyPasswordAsync(
            admin.Id,
            TestConfiguration.AdminPassword,
            cancellationToken));

        Assert.Equal(
            1L,
            await CountAsync(
                database,
                "asp_net_user_roles",
                $"user_id = {admin.Id.Value.ToString(CultureInfo.InvariantCulture)}",
                cancellationToken));
    }

    // Compose forwards an unset Admin__FirstName as "", which a ?? fallback would accept.
    [Theory]
    [InlineData("", "", "Адміністратор", "Системи")]
    [InlineData("   ", "  ", "Адміністратор", "Системи")]
    [InlineData("Ірина", "Коваль", "Ірина", "Коваль")]
    public async Task A_blank_admin_name_falls_back_and_a_configured_one_is_stored(
        string firstName,
        string lastName,
        string expectedFirstName,
        string expectedLastName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            migrate: true,
            settings: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Admin:FirstName"] = firstName,
                ["Admin:LastName"] = lastName,
            });

        await database.Seeder.SeedAsync(cancellationToken);

        await using var unitOfWork = await database.UnitOfWorkFactory.CreateAsync(cancellationToken);
        var admin = await unitOfWork.Users.FindByEmailAsync(TestConfiguration.AdminEmail, cancellationToken);

        Assert.NotNull(admin);
        Assert.Equal(expectedFirstName, admin.FirstName);
        Assert.Equal(expectedLastName, admin.LastName);
    }

    private static Task<long> AdminCountAsync(TestDatabase database, CancellationToken cancellationToken) =>
        CountAsync(
            database,
            "asp_net_users",
            $"normalized_email = '{TestConfiguration.AdminEmail.ToUpperInvariant()}'",
            cancellationToken);

    private static async Task<long> CountAsync(
        TestDatabase database,
        string table,
        string predicate,
        CancellationToken cancellationToken)
    {
        var value = await database.ScalarAsync(
            $"SELECT COUNT(*) FROM {table} WHERE {predicate}",
            cancellationToken);

        return Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }
}
