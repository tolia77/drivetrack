using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using DriveTrack.Domain.Vehicles;
using DriveTrack.Infrastructure.Identity;
using DriveTrack.Infrastructure.Persistence;

namespace DriveTrack.Integration.Tests.Support;

internal static class Seed
{
    // Offset zero: the only offset storage permits.
    public static readonly DateTimeOffset Instant = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    public static Location Location(double latitude = 50.4501, double longitude = 30.5234) =>
        new(latitude, longitude, null, null);

    public static async Task<ApplicationUser> UserAsync(
        AppDbContext context,
        CancellationToken cancellationToken)
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];

        var user = new ApplicationUser
        {
            FirstName = "Test",
            LastName = "Person",
            UserName = $"user-{suffix}",
            NormalizedUserName = $"USER-{suffix}".ToUpperInvariant(),
            Email = $"{suffix}@drivetrack.test",
            NormalizedEmail = $"{suffix}@DRIVETRACK.TEST".ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };

        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);

        return user;
    }

    public static async Task<Client> ClientAsync(
        AppDbContext context,
        CancellationToken cancellationToken)
    {
        var user = await UserAsync(context, cancellationToken);

        var client = new Client
        {
            UserId = new UserId(user.Id),
            PhoneNumber = "+380441234567",
        };

        context.Clients.Add(client);
        await context.SaveChangesAsync(cancellationToken);

        return client;
    }

    public static async Task<Driver> DriverAsync(
        AppDbContext context,
        CancellationToken cancellationToken,
        int? vehicleId = null)
    {
        var user = await UserAsync(context, cancellationToken);

        var driver = new Driver
        {
            UserId = new UserId(user.Id),
            LicenseNumber = Guid.NewGuid().ToString("N")[..10],
            VehicleId = vehicleId,
        };

        context.Drivers.Add(driver);
        await context.SaveChangesAsync(cancellationToken);

        return driver;
    }

    public static async Task<Vehicle> VehicleAsync(
        AppDbContext context,
        CancellationToken cancellationToken,
        string? licensePlate = null)
    {
        var vehicle = new Vehicle
        {
            Model = "Renault Master",
            LicensePlate = licensePlate ?? Guid.NewGuid().ToString("N")[..10],
            CapacityKg = 1200m,
            Mileage = 42_000,
            NextMaintenanceDate = new DateOnly(2026, 12, 1),
        };

        context.Vehicles.Add(vehicle);
        await context.SaveChangesAsync(cancellationToken);

        return vehicle;
    }

    // Non-Pending statuses are reached through TryChangeStatus, so seeded rows are ones production could produce.
    public static Delivery NewDelivery(
        ClientId? clientId = null,
        DriverId? driverId = null,
        decimal packageWeightKg = 12.5m,
        DateTimeOffset? windowEarliestAt = null,
        DateTimeOffset? windowLatestAt = null,
        DeliveryStatus status = DeliveryStatus.Pending)
    {
        var delivery = new Delivery
        {
            ClientId = clientId,
            DriverId = driverId,
            PickupLocation = Location(),
            DropoffLocation = Location(49.8397, 24.0297),
            PackageDetails = "One pallet of coursework",
            PackageWeightKg = packageWeightKg,
            DeliveryNotes = null,
            WindowEarliestAt = windowEarliestAt,
            WindowLatestAt = windowLatestAt,
            CreatedAt = Instant,
        };

        Advance(delivery, status);

        return delivery;
    }

    public static void Advance(Delivery delivery, DeliveryStatus target)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        if (delivery.Status == target)
        {
            return;
        }

        var from = delivery.Status;

        // Checked first: TryChangeStatus reports rather than throws, so a failed walk would leave a half-advanced entity.
        if (!Reaches(from, target))
        {
            throw Unreachable(from, target);
        }

        if (!Delivery.NextStatuses(from).Contains(target)
            && !delivery.TryChangeStatus(DeliveryStatus.InTransit))
        {
            throw Unreachable(from, target);
        }

        if (!delivery.TryChangeStatus(target))
        {
            throw Unreachable(from, target);
        }
    }

    private static bool Reaches(DeliveryStatus from, DeliveryStatus target) =>
        Delivery.NextStatuses(from).Contains(target)
        || (Delivery.NextStatuses(from).Contains(DeliveryStatus.InTransit)
            && Delivery.NextStatuses(DeliveryStatus.InTransit).Contains(target));

    private static InvalidOperationException Unreachable(DeliveryStatus from, DeliveryStatus target) =>
        new("The lifecycle does not reach " + target + " from " + from
            + " in two moves; Seed.Advance has to be re-read.");

    public static async Task<Delivery> DeliveryAsync(
        AppDbContext context,
        CancellationToken cancellationToken,
        ClientId? clientId = null,
        DriverId? driverId = null)
    {
        var delivery = NewDelivery(clientId, driverId);

        context.Deliveries.Add(delivery);
        await context.SaveChangesAsync(cancellationToken);

        return delivery;
    }

    public static Review NewReview(
        int deliveryId,
        ClientId clientId,
        int rating = 5,
        string text = "усе добре") =>
        new()
        {
            DeliveryId = deliveryId,
            ClientId = clientId,
            Rating = rating,
            Text = text,
            CreatedAt = Instant,
        };

    public static TimelineEntry NewTimelineEntry(
        int deliveryId,
        UserId? actorUserId,
        DeliveryStatus? previousStatus = DeliveryStatus.Pending,
        DeliveryStatus? newStatus = DeliveryStatus.InTransit,
        string? note = null,
        DateTimeOffset? occurredAt = null) =>
        new(
            deliveryId,
            actorUserId,
            "Test Person",

            UserRole.Dispatcher,
            previousStatus,
            newStatus,
            note,
            occurredAt ?? Instant);
}
