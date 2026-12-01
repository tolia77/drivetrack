using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Abstractions.Persistence;

public interface IDeliveryRepository
{
    /// <summary>
    /// Must stay un-included and tracked: the delete path loads through here, and a tracked timeline
    /// entry makes EF cascade at trigger depth 1, where the append-only guard raises.
    /// </summary>
    Task<Delivery?> GetByIdAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// Null when missing or not visible to <paramref name="scope"/> (non-disclosing 404). AsNoTracking,
    /// and deliberately not an overload of <see cref="GetByIdAsync"/>, which the delete path needs tracked.
    /// </summary>
    Task<Delivery?> FindVisibleAsync(int id, AccessScope scope, CancellationToken cancellationToken);

    /// <summary>
    /// Scope is applied in the query, before paging. Default order is id descending (insertion order);
    /// every order ends on the id so OFFSET never repeats or skips a row.
    /// </summary>
    Task<Paged<DeliveryRow>> ListAsync(
        AccessScope scope,
        DeliveryListCriteria criteria,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Delivery>> ListVisibleAsync(AccessScope scope, CancellationToken cancellationToken);

    Task<IReadOnlyList<Delivery>> ListByIdsAsync(
        AccessScope scope,
        IReadOnlyCollection<int> ids,
        CancellationToken cancellationToken);

    /// <summary>Only Pending and InTransit count: finished parcels must not block a fleet change.</summary>
    Task<decimal?> FindHeaviestActiveWeightForDriverAsync(
        DriverId driverId,
        CancellationToken cancellationToken);

    /// <summary>A status no delivery holds is absent rather than zero.</summary>
    Task<IReadOnlyList<DeliveryStatusCount>> CountByStatusAsync(CancellationToken cancellationToken);

    Task<int> CountOverdueAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<int> CountUnassignedOpenAsync(CancellationToken cancellationToken);

    /// <summary>Window start in [<paramref name="from"/>, <paramref name="until"/>), earliest first.</summary>
    Task<IReadOnlyList<Delivery>> ListOpenStartingBetweenAsync(
        DateTimeOffset from,
        DateTimeOffset until,
        int limit,
        CancellationToken cancellationToken);

    void Add(Delivery delivery);

    void Remove(Delivery delivery);
}
