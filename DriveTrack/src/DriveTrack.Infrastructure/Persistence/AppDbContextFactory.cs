using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DriveTrack.Infrastructure.Persistence;

/// <summary>Design-time factory for <c>dotnet ef</c>; the fallback connection string only selects the provider.</summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    private const string DesignTimeFallbackConnectionString =
        "Host=localhost;Port=5432;Database=drivetrack;Username=drivetrack;Password=design-time";

    public AppDbContext CreateDbContext(string[] args)
    {
        // Whitespace check: an exported-but-empty variable is common, and UseNpgsql("") throws.
        var configured = Environment.GetEnvironmentVariable("ConnectionStrings__Default");

        var connectionString = string.IsNullOrWhiteSpace(configured)
            ? DesignTimeFallbackConnectionString
            : configured;

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AppDbContext(options);
    }
}
