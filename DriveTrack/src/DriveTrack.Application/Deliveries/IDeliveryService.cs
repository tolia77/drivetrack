using DriveTrack.Application.Common.Paging;

namespace DriveTrack.Application.Deliveries;

public interface IDeliveryService
{
    Task<Common.Paging.Paged<DeliverySummary>> ListAsync(
        ListDeliveriesQuery query,
        CancellationToken cancellationToken);

    Task<Common.Paging.Paged<AssignedDeliverySummary>> ListMineAsync(
        ListDeliveriesQuery query,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AssignedDeliverySummary>> ListAllMineAsync(CancellationToken cancellationToken);

    Task<DeliverySummary> GetAsync(int id, CancellationToken cancellationToken);

    // A delivery outside the caller's scope is a 404, not a 403, so its existence is not disclosed.
    Task<AssignedDeliverySummary> GetMineAsync(int id, CancellationToken cancellationToken);

    // Ids with no row are omitted rather than failing the whole batch.
    Task<IReadOnlyList<DeliverySummary>> ListByIdsAsync(
        IReadOnlyCollection<int> ids,
        CancellationToken cancellationToken);

    Task<DeliverySummary> CreateAsync(
        CreateDeliveryCommand command,
        CancellationToken cancellationToken);

    Task<AssignedDeliverySummary> RequestAsync(
        RequestDeliveryCommand command,
        CancellationToken cancellationToken);

    Task<DeliverySummary> UpdateAsync(
        int id,
        UpdateDeliveryCommand command,
        CancellationToken cancellationToken);

    Task DeleteAsync(int id, CancellationToken cancellationToken);

    Task<TimelineEntryView> ChangeStatusAsync(
        int id,
        ChangeDeliveryStatusCommand command,
        CancellationToken cancellationToken);

    Task<TimelineEntryView> AddNoteAsync(
        int id,
        AddDeliveryNoteCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TimelineEntryView>> ListTimelineAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlaceMatch>> SearchPlacesAsync(
        SearchPlacesQuery query,
        CancellationToken cancellationToken);
}
