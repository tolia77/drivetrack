using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DriveTrack.Infrastructure.Persistence;

/// <summary>Never calls EnsureCreated or swallows a failure: failing loudly at start beats a broken request later.</summary>
public sealed class DatabaseMigrator(
    IDbContextFactory<AppDbContext> contextFactory,
    ILogger<DatabaseMigrator> logger)
{
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var pending = (await context.Database
            .GetPendingMigrationsAsync(cancellationToken))
            .ToList();

        if (pending.Count == 0)
        {
            logger.LogInformation("Database is already at the latest migration; nothing to apply.");
            return;
        }

        logger.LogInformation(
            "Applying {Count} pending migration(s): {Migrations}.",
            pending.Count,
            string.Join(", ", pending));

        await context.Database.MigrateAsync(cancellationToken);

        logger.LogInformation("Migrations applied.");
    }
}
