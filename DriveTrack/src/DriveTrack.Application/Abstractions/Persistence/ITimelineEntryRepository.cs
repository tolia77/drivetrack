using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Abstractions.Persistence;

/// <summary>Append-only: no update or delete member by design; a correction is a new entry.</summary>
public interface ITimelineEntryRepository
{
    void Add(TimelineEntry entry);

    Task<IReadOnlyList<TimelineEntry>> ListLatestAsync(int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<int>> ListDeliveryIdsMovedToAsync(
        DeliveryStatus status,
        DateTimeOffset from,
        DateTimeOffset until,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TimelineEntry>> ListForDeliveryAsync(
        int deliveryId,
        CancellationToken cancellationToken);
}
