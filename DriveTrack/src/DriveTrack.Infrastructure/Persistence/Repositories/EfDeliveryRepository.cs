using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfDeliveryRepository(AppDbContext context) : IDeliveryRepository
{
    // Matches the board's 0.##### coordinate format so filtering on the shown text finds the row.
    // Rounded via numeric and back to double: PostgreSQL has no two-argument round for a double, and
    // numeric's text would keep trailing zeros.
    private const int CoordinateDecimals = 5;

    public Task<Delivery?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        // No Include, deliberately: a tracked timeline entry would make EF delete it at trigger depth 1,
        // where the append-only guard raises.
        context.Deliveries.FirstOrDefaultAsync(delivery => delivery.Id == id, cancellationToken);

    public Task<Delivery?> FindVisibleAsync(
        int id,
        AccessScope scope,
        CancellationToken cancellationToken)
    {
        var rows = context.Deliveries.AsNoTracking().Where(delivery => delivery.Id == id);

        // Out-of-scope rows are filtered in SQL so the answer is 404 and existence is not disclosed.
        if (scope.DriverId is { } driverId)
        {
            rows = rows.Where(delivery => delivery.DriverId == driverId);
        }

        if (scope.ClientId is { } clientId)
        {
            rows = rows.Where(delivery => delivery.ClientId == clientId);
        }

        return rows.FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<Paged<DeliveryRow>> ListAsync(
        AccessScope scope,
        DeliveryListCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var deliveries = Scoped(context.Deliveries.AsNoTracking(), scope);

        if (criteria.Status is { } status)
        {
            deliveries = deliveries.Where(delivery => delivery.Status == status);
        }

        if (criteria.CreatedFrom is { } from)
        {
            var start = from.ToUniversalTime();

            deliveries = deliveries.Where(delivery => delivery.CreatedAt >= start);
        }

        if (criteria.CreatedBefore is { } before)
        {
            var end = before.ToUniversalTime();

            deliveries = deliveries.Where(delivery => delivery.CreatedAt < end);
        }

        if (criteria.OverdueAt is { } now)
        {
            // Npgsql only writes a DateTimeOffset parameter at offset zero.
            deliveries = deliveries.Where(OverdueRule.At(now.ToUniversalTime()));
        }

        if (ListQueries.Term(criteria.PackageDetails) is { } details)
        {
            var pattern = ListQueries.Contains(details);

            deliveries = deliveries.Where(delivery =>
                EF.Functions.ILike(delivery.PackageDetails, pattern, ListQueries.EscapeCharacter));
        }

        if (ListQueries.Term(criteria.DeliveryNotes) is { } notes)
        {
            var pattern = ListQueries.Contains(notes);

            deliveries = deliveries.Where(delivery =>
                EF.Functions.ILike(delivery.DeliveryNotes!, pattern, ListQueries.EscapeCharacter));
        }

        // Correlated subqueries rather than joins, so an unassigned delivery stays with a null name.
        // (int)(object) is the one translatable spelling of the integer behind a typed id.
        var rows = deliveries.Select(delivery => new Row
        {
            Delivery = delivery,
            DriverName = context.Drivers
                .Where(driver => driver.Id == delivery.DriverId)
                .Join(
                    context.Users,
                    driver => (int)(object)driver.UserId,
                    user => user.Id,
                    (driver, user) => user)
                .Select(AccountNames.Display)
                .FirstOrDefault(),
            ClientName = context.Clients
                .Where(client => client.Id == delivery.ClientId)
                .Join(
                    context.Users,
                    client => (int)(object)client.UserId,
                    user => user.Id,
                    (client, user) => user)
                .Select(AccountNames.Display)
                .FirstOrDefault(),
            Pickup = delivery.PickupLocation.Address == null || delivery.PickupLocation.Address.Trim() == string.Empty
                ? ((double)Math.Round((decimal)delivery.PickupLocation.Latitude, CoordinateDecimals)).ToString()
                    + "; " + ((double)Math.Round((decimal)delivery.PickupLocation.Longitude, CoordinateDecimals)).ToString()
                : delivery.PickupLocation.Address,
            Dropoff = delivery.DropoffLocation.Address == null || delivery.DropoffLocation.Address.Trim() == string.Empty
                ? ((double)Math.Round((decimal)delivery.DropoffLocation.Latitude, CoordinateDecimals)).ToString()
                    + "; " + ((double)Math.Round((decimal)delivery.DropoffLocation.Longitude, CoordinateDecimals)).ToString()
                : delivery.DropoffLocation.Address,
            Due = delivery.WindowEarliestAt ?? delivery.WindowLatestAt,
        });

        if (ListQueries.Term(criteria.Driver) is { } driverName)
        {
            var pattern = ListQueries.Contains(driverName);

            rows = rows.Where(row => EF.Functions.ILike(row.DriverName!, pattern, ListQueries.EscapeCharacter));
        }

        if (ListQueries.Term(criteria.Client) is { } clientName)
        {
            var pattern = ListQueries.Contains(clientName);

            rows = rows.Where(row => EF.Functions.ILike(row.ClientName!, pattern, ListQueries.EscapeCharacter));
        }

        if (ListQueries.Term(criteria.Pickup) is { } pickup)
        {
            var pattern = ListQueries.Contains(pickup);

            rows = rows.Where(row => EF.Functions.ILike(row.Pickup, pattern, ListQueries.EscapeCharacter));
        }

        if (ListQueries.Term(criteria.Dropoff) is { } dropoff)
        {
            var pattern = ListQueries.Contains(dropoff);

            rows = rows.Where(row => EF.Functions.ILike(row.Dropoff, pattern, ListQueries.EscapeCharacter));
        }

        var descending = criteria.Descending;

        // Every order ends on the id so paging never repeats or skips a row.
        var page = await rows.ToPageAsync(
            filtered => criteria.Sort switch
            {
                // Deliveries with no window sort last in both directions.
                DeliverySort.Window => filtered.SortNullsLastBy(row => row.Due, descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),
                DeliverySort.Driver => filtered.SortBy(row => row.DriverName ?? string.Empty, descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),
                DeliverySort.Client => filtered.SortBy(row => row.ClientName ?? string.Empty, descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),
                DeliverySort.Pickup => filtered.SortBy(row => row.Pickup, descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),
                DeliverySort.Dropoff => filtered.SortBy(row => row.Dropoff, descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),
                DeliverySort.PackageDetails => filtered.SortBy(row => row.Delivery.PackageDetails, descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),
                DeliverySort.DeliveryNotes => filtered
                    .SortBy(row => row.Delivery.DeliveryNotes ?? string.Empty, descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),

                // By lifecycle rank, not alphabetically.
                DeliverySort.Status => filtered
                    .SortBy(ListQueries.Rank<Row, DeliveryStatus>(row => row.Delivery.Status), descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),
                DeliverySort.CreatedAt => filtered.SortBy(row => row.Delivery.CreatedAt, descending)
                    .ThenSortBy(row => row.Delivery.Id, descending),

                _ => filtered.SortBy(row => row.Delivery.Id, !descending),
            },
            criteria.Offset,
            criteria.Limit,
            cancellationToken);

        return page.Map(row => new DeliveryRow(row.Delivery, row.DriverName, row.ClientName));
    }

    public async Task<IReadOnlyList<Delivery>> ListVisibleAsync(
        AccessScope scope,
        CancellationToken cancellationToken) =>
        await Scoped(context.Deliveries.AsNoTracking(), scope)
            .OrderByDescending(delivery => delivery.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Delivery>> ListByIdsAsync(
        AccessScope scope,
        IReadOnlyCollection<int> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);

        if (ids.Count == 0)
        {
            // PostgreSQL cannot run an empty IN () clause.
            return [];
        }

        var keys = ids.Distinct().ToArray();

        var rows = context.Deliveries
            .AsNoTracking()
            .Where(delivery => keys.Contains(delivery.Id));

        // Scoped in SQL so naming an id cannot reveal a delivery outside the caller's scope.
        if (scope.DriverId is { } driverId)
        {
            rows = rows.Where(delivery => delivery.DriverId == driverId);
        }

        if (scope.ClientId is { } clientId)
        {
            rows = rows.Where(delivery => delivery.ClientId == clientId);
        }

        return await rows.ToListAsync(cancellationToken);
    }

    public Task<decimal?> FindHeaviestActiveWeightForDriverAsync(
        DriverId driverId,
        CancellationToken cancellationToken) =>
        // Max rather than Sum: a vehicle carries one parcel at a time. Max over a nullable projection
        // returns null for an empty set instead of throwing.
        context.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.DriverId == driverId)
            .Where(delivery => delivery.Status == DeliveryStatus.Pending
                || delivery.Status == DeliveryStatus.InTransit)
            .Select(delivery => (decimal?)delivery.PackageWeightKg)
            .MaxAsync(cancellationToken);

    public async Task<IReadOnlyList<DeliveryStatusCount>> CountByStatusAsync(
        CancellationToken cancellationToken) =>
        await context.Deliveries
            .AsNoTracking()
            .GroupBy(delivery => delivery.Status)
            .Select(group => new DeliveryStatusCount(group.Key, group.Count()))
            .ToListAsync(cancellationToken);

    public Task<int> CountOverdueAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        // Npgsql only writes a DateTimeOffset parameter at offset zero.
        context.Deliveries
            .AsNoTracking()
            .CountAsync(OverdueRule.At(now.ToUniversalTime()), cancellationToken);

    public Task<int> CountUnassignedOpenAsync(CancellationToken cancellationToken) =>
        context.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.DriverId == null)
            .Where(delivery => delivery.Status == DeliveryStatus.Pending
                || delivery.Status == DeliveryStatus.InTransit)
            .CountAsync(cancellationToken);

    public async Task<IReadOnlyList<Delivery>> ListOpenStartingBetweenAsync(
        DateTimeOffset from,
        DateTimeOffset until,
        int limit,
        CancellationToken cancellationToken)
    {
        var start = from.ToUniversalTime();
        var end = until.ToUniversalTime();

        return await context.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.Status == DeliveryStatus.Pending
                || delivery.Status == DeliveryStatus.InTransit)
            .Where(delivery => delivery.WindowEarliestAt >= start && delivery.WindowEarliestAt < end)
            .OrderBy(delivery => delivery.WindowEarliestAt)
            .ThenBy(delivery => delivery.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public void Add(Delivery delivery) => context.Deliveries.Add(delivery);

    public void Remove(Delivery delivery) => context.Deliveries.Remove(delivery);

    private static IQueryable<Delivery> Scoped(IQueryable<Delivery> rows, AccessScope scope)
    {
        if (scope.DriverId is { } driverId)
        {
            rows = rows.Where(delivery => delivery.DriverId == driverId);
        }

        if (scope.ClientId is { } clientId)
        {
            rows = rows.Where(delivery => delivery.ClientId == clientId);
        }

        return rows;
    }

    // Populated by an object initializer so EF can translate queries over it.
    private sealed class Row
    {
        public Delivery Delivery { get; init; } = null!;

        public string? DriverName { get; init; }

        public string? ClientName { get; init; }

        public string Pickup { get; init; } = string.Empty;

        public string Dropoff { get; init; } = string.Empty;

        public DateTimeOffset? Due { get; init; }
    }
}
