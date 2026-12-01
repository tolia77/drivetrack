using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Chat;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Notifications;
using DriveTrack.Domain.Reviews;
using DriveTrack.Domain.Shifts;
using DriveTrack.Domain.Vehicles;
using DriveTrack.Infrastructure.Identity;
using DriveTrack.Infrastructure.Persistence.Converters;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence;

/// <summary>Derives from IdentityDbContext so an account and its subtype row commit in one transaction.</summary>
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>(options)
{
    public DbSet<Client> Clients => Set<Client>();

    public DbSet<Driver> Drivers => Set<Driver>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<Delivery> Deliveries => Set<Delivery>();

    public DbSet<TimelineEntry> TimelineEntries => Set<TimelineEntry>();

    public DbSet<ProofOfDelivery> ProofOfDeliveries => Set<ProofOfDelivery>();

    public DbSet<NotificationAttempt> NotificationAttempts => Set<NotificationAttempt>();

    public DbSet<Shift> Shifts => Set<Shift>();

    public DbSet<Review> Reviews => Set<Review>();

    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Identity's mapping first, so configurations below can extend it.
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        configurationBuilder.Properties<UserId>().HaveConversion<UserIdConverter>();
        configurationBuilder.Properties<DriverId>().HaveConversion<DriverIdConverter>();
        configurationBuilder.Properties<ClientId>().HaveConversion<ClientIdConverter>();

        // A convention, so configuration added later cannot escape the naming policy.
        configurationBuilder.Conventions.Add(_ => new SnakeCaseNamingConvention());
    }
}
