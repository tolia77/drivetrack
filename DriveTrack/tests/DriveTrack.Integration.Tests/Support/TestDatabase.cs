using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Identity;
using DriveTrack.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DriveTrack.Integration.Tests.Support;

internal sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _adminConnectionString;
    private readonly string _name;
    private readonly ServiceProvider _services;

    private TestDatabase(
        string adminConnectionString,
        string name,
        string connectionString,
        ServiceProvider services)
    {
        _adminConnectionString = adminConnectionString;
        _name = name;
        _services = services;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public IDbContextFactory<AppDbContext> ContextFactory =>
        _services.GetRequiredService<IDbContextFactory<AppDbContext>>();

    public IUnitOfWorkFactory UnitOfWorkFactory =>
        _services.GetRequiredService<IUnitOfWorkFactory>();

    public DatabaseMigrator Migrator => _services.GetRequiredService<DatabaseMigrator>();

    public IdentitySeeder Seeder => _services.GetRequiredService<IdentitySeeder>();

    public static async Task<TestDatabase> CreateAsync(
        string adminConnectionString,
        CancellationToken cancellationToken,
        bool migrate = true,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var name = "drivetrack_" + Guid.NewGuid().ToString("N")[..12];

        await using (var connection = new NpgsqlConnection(adminConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE \"{name}\"";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Database = name,
        }.ConnectionString;

        var services = BuildProvider(connectionString, settings);
        var database = new TestDatabase(adminConnectionString, name, connectionString, services);

        if (migrate)
        {
            await services.GetRequiredService<DatabaseMigrator>().MigrateAsync(cancellationToken);
        }

        return database;
    }

    public static ServiceProvider BuildProvider(
        string connectionString,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = connectionString;

        foreach (var setting in settings ?? new Dictionary<string, string?>(StringComparer.Ordinal))
        {
            values[setting.Key] = setting.Value;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();

        // IdentitySeeder reads Admin:* itself, and AddInfrastructure does not register configuration.
        services.AddSingleton<IConfiguration>(configuration);
        services.AddInfrastructure(configuration, new TestHostEnvironment());

        return services.BuildServiceProvider();
    }

    public Task<AppDbContext> CreateContextAsync(CancellationToken cancellationToken) =>
        ContextFactory.CreateDbContextAsync(cancellationToken);

    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        return connection;
    }

    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<object?> ScalarAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        var value = await command.ExecuteScalarAsync(cancellationToken);

        return value is DBNull ? null : value;
    }

    public static async Task<bool> TableExistsAsync(
        string connectionString,
        string table,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();

        // Case-sensitive: EF names the history table "__EFMigrationsHistory".
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_catalog.pg_class c
                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                WHERE c.relname = @name
                  AND c.relkind = 'r'
                  AND n.nspname = 'public')
            """;
        command.Parameters.AddWithValue("name", table);

        var result = await command.ExecuteScalarAsync(cancellationToken);

        return result is true;
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();

        NpgsqlConnection.ClearAllPools();

        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)";
        await command.ExecuteNonQueryAsync();
    }
}
