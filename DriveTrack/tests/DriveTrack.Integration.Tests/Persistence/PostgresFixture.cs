using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(DriveTrack.Integration.Tests.Persistence.PostgresFixture))]

namespace DriveTrack.Integration.Tests.Persistence;

// An assembly fixture rather than a collection fixture so suites run in parallel; each test gets its own
// database. Built lazily because the build's filtered test run constructs it too, and
// PostgreSqlBuilder.Build() already validates the Docker endpoint.
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly Lazy<Task<PostgreSqlContainer>> _container = new(
        static async () =>
        {
            var container = new PostgreSqlBuilder("postgres:18-alpine")
                .WithDatabase("drivetrack")
                .WithUsername("drivetrack")
                .WithPassword("drivetrack-tests")
                .Build();

            await container.StartAsync();

            return container;
        },
        // Suites run in parallel; this mode runs the factory once and shares the task.
        LazyThreadSafetyMode.ExecutionAndPublication);

    // Blocking is safe: xUnit v3 installs no synchronization context to deadlock against.
    public string ConnectionString => _container.Value.GetAwaiter().GetResult().GetConnectionString();

    // Deliberately empty: xUnit initializes assembly fixtures before filtering, so starting here would defeat the laziness.
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (!_container.IsValueCreated)
        {
            return;
        }

        await (await _container.Value).DisposeAsync();
    }
}
