using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Dashboard;

// Reads are awaited one at a time: the unit of work's context is not safe for concurrent use.
public sealed class DashboardService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IDashboardService
{
    /// <summary>Ukrainian alphabetical order for driver names (Є after Е, І after И).</summary>
    private static readonly StringComparer UkrainianOrder =
        StringComparer.Create(CultureInfo.GetCultureInfo("uk-UA"), ignoreCase: false);

    public const int TodayLimit = 5;

    public const int DriverLimit = 5;

    public const int ActivityLimit = 5;

    public const int ConversationLimit = 3;

    public const int VehicleLimit = 3;

    public const int ReviewLimit = 2;

    public async Task<DashboardView> GetAsync(CancellationToken cancellationToken)
    {
        accessGuard.RequireRole(UserRole.Dispatcher);

        var now = timeProvider.GetUtcNow();
        var zone = timeProvider.LocalTimeZone;
        var localNow = TimeZoneInfo.ConvertTime(now, zone);
        var (todayStart, todayEnd) = LocalDay(localNow, zone);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var me = await unitOfWork.Users.GetByIdAsync(currentUser.UserId, cancellationToken);

        var byStatus = await unitOfWork.Deliveries.CountByStatusAsync(cancellationToken);
        var overdue = await unitOfWork.Deliveries.CountOverdueAsync(now, cancellationToken);
        var unassigned = await unitOfWork.Deliveries.CountUnassignedOpenAsync(cancellationToken);

        var deliveredToday = await unitOfWork.TimelineEntries.ListDeliveryIdsMovedToAsync(
            DeliveryStatus.Delivered,
            todayStart,
            todayEnd,
            cancellationToken);

        var withProof = await unitOfWork.ProofOfDeliveries.CountForDeliveriesAsync(
            deliveredToday,
            cancellationToken);

        var onDuty = (await unitOfWork.Shifts.ListOpenDriverIdsAsync(cancellationToken)).ToHashSet();
        var firstShift = await unitOfWork.Shifts.FindEarliestOpenStartAsync(cancellationToken);

        var driverNames = Names(
            await unitOfWork.Users.ListByRoleAsync(UserRole.Driver, cancellationToken),
            account => account.DriverId);

        var clientNames = Names(
            await unitOfWork.Users.ListByRoleAsync(UserRole.Client, cancellationToken),
            account => account.ClientId);

        var today = await unitOfWork.Deliveries.ListOpenStartingBetweenAsync(
            todayStart,
            todayEnd,
            TodayLimit,
            cancellationToken);

        var drivers = await unitOfWork.Drivers.ListAsync(cancellationToken);
        var ratings = (await unitOfWork.Reviews.ListDriverRatingsAsync(
                [.. drivers.Select(driver => driver.Id)],
                cancellationToken))
            .ToDictionary(rating => rating.DriverId);

        var activity = await unitOfWork.TimelineEntries.ListLatestAsync(ActivityLimit, cancellationToken);

        var reviews = await unitOfWork.Reviews.ListAsync(
            new AccessScope(null, null),
            0,
            ReviewLimit,
            cancellationToken);

        var referenced = (await unitOfWork.Deliveries.ListByIdsAsync(
                new AccessScope(null, null),
                [.. activity.Select(entry => entry.DeliveryId).Concat(reviews.Select(review => review.DeliveryId))],
                cancellationToken))
            .ToDictionary(delivery => delivery.Id);

        // Chat seam (IMessageRepository): removing the chat module removes this block.
        // Administrators take no part in chat, so they get no conversations card.
        IReadOnlyList<DashboardConversation>? conversations = null;

        if (currentUser.Role == UserRole.Dispatcher)
        {
            conversations =
            [
                .. (await unitOfWork.Messages.ListLatestPerDriverAsync(ConversationLimit, cancellationToken))
                    .Select(message => new DashboardConversation(
                        message.DriverId,
                        Name(driverNames, message.DriverId),
                        message.Text,
                        message.SentAt)),
            ];
        }

        var vehicles = await unitOfWork.Vehicles.ListByNextMaintenanceAsync(VehicleLimit, cancellationToken);

        int Count(DeliveryStatus status) =>
            byStatus.FirstOrDefault(row => row.Status == status)?.Count ?? 0;

        return new DashboardView(
            me?.FirstName ?? string.Empty,
            localNow,
            Count(DeliveryStatus.Pending),
            Count(DeliveryStatus.InTransit),
            overdue,
            unassigned,
            deliveredToday.Count,
            withProof,
            drivers.Count(driver => onDuty.Contains(driver.Id)),
            drivers.Count,
            firstShift,
            [
                .. today.Select(delivery => new DashboardDelivery(
                    delivery.Id,
                    delivery.WindowEarliestAt,
                    delivery.WindowLatestAt,
                    View(delivery.DropoffLocation),
                    delivery.DriverId is { } driverId ? Name(driverNames, driverId) : null,
                    OverdueRule.IsOverdue(delivery, now),
                    delivery.Status)),
            ],
            [
                .. drivers
                    .Select(driver =>
                    {
                        var rating = ratings.GetValueOrDefault(driver.Id);

                        return new DashboardDriver(
                            driver.Id,
                            Name(driverNames, driver.Id),
                            driver.Vehicle?.Model,
                            driver.Vehicle?.LicensePlate,
                            rating?.Average,
                            rating?.ReviewCount ?? 0,
                            onDuty.Contains(driver.Id));
                    })
                    // On duty first, then name in Ukrainian collation (ordinal puts Є, І, Ї before А), then id for stability.
                    .OrderByDescending(driver => driver.OnDuty)
                    .ThenBy(driver => driver.Name, UkrainianOrder)
                    .ThenBy(driver => driver.Id.Value)
                    .Take(DriverLimit),
            ],
            [
                .. activity.Select(entry => new DashboardActivity(
                    entry.Id,
                    entry.ActorDisplayName,
                    entry.ActorRole,
                    KindOf(entry),
                    entry.PreviousStatus,
                    entry.NewStatus,
                    entry.Note,
                    referenced.TryGetValue(entry.DeliveryId, out var delivery)
                        ? View(delivery.DropoffLocation)
                        : null,
                    entry.OccurredAt)),
            ],
            conversations,
            [
                .. vehicles.Select(vehicle => new DashboardVehicle(
                    vehicle.Id,
                    vehicle.Model,
                    vehicle.LicensePlate,
                    vehicle.NextMaintenanceDate,
                    vehicle.Mileage)),
            ],
            [
                .. reviews.Select(review => new DashboardReview(
                    review.Id,
                    review.Rating,
                    Name(clientNames, review.ClientId),
                    referenced.TryGetValue(review.DeliveryId, out var reviewed)
                        && reviewed.DriverId is { } reviewedDriver
                        ? Name(driverNames, reviewedDriver)
                        : null,
                    review.Text,
                    review.CreatedAt)),
            ]);
    }

    /// <summary>The local day as two instants; each bound takes its own offset, so a DST-crossing day is still one day.</summary>
    private static (DateTimeOffset Start, DateTimeOffset End) LocalDay(
        DateTimeOffset localNow,
        TimeZoneInfo zone)
    {
        var midnight = localNow.Date;
        var next = midnight.AddDays(1);

        return (
            new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)),
            new DateTimeOffset(next, zone.GetUtcOffset(next)));
    }

    private static DashboardActivityKind KindOf(TimelineEntry entry) =>
        (entry.PreviousStatus, entry.NewStatus) switch
        {
            (null, null) => DashboardActivityKind.Comment,
            (null, _) => DashboardActivityKind.Created,
            _ => DashboardActivityKind.StatusChange,
        };

    private static Dictionary<TKey, string> Names<TKey>(
        IReadOnlyList<UserAccount> accounts,
        Func<UserAccount, TKey?> key)
        where TKey : struct
    {
        var names = new Dictionary<TKey, string>();

        foreach (var account in accounts)
        {
            if (key(account) is { } id)
            {
                names[id] = account.DisplayName;
            }
        }

        return names;
    }

    private static string Name<TKey>(Dictionary<TKey, string> names, TKey id)
        where TKey : notnull =>
        names.TryGetValue(id, out var name) ? name : string.Empty;

    private static LocationView View(Location location) =>
        new(new MapLocation(location.Latitude, location.Longitude), location.Address);
}
