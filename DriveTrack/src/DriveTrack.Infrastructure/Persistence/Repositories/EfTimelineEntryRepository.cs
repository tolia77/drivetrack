using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Domain.Deliveries;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfTimelineEntryRepository(AppDbContext context) : ITimelineEntryRepository
{
    public void Add(TimelineEntry entry) => context.TimelineEntries.Add(entry);

    public async Task<IReadOnlyList<TimelineEntry>> ListLatestAsync(
        int limit,
        CancellationToken cancellationToken) =>
        await context.TimelineEntries
            // Untracked for the append-only guard; see ListForDeliveryAsync.
            .AsNoTracking()
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<int>> ListDeliveryIdsMovedToAsync(
        DeliveryStatus status,
        DateTimeOffset from,
        DateTimeOffset until,
        CancellationToken cancellationToken)
    {
        var start = from.ToUniversalTime();
        var end = until.ToUniversalTime();

        return await context.TimelineEntries
            .AsNoTracking()
            .Where(entry => entry.NewStatus == status)
            .Where(entry => entry.OccurredAt >= start && entry.OccurredAt < end)
            .Select(entry => entry.DeliveryId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TimelineEntry>> ListForDeliveryAsync(
        int deliveryId,
        CancellationToken cancellationToken) =>
        await context.TimelineEntries
            // Required by the append-only guard: a tracked entry would be deleted by EF's client cascade
            // at trigger depth 1, which the guard rejects. Untracked, the database cascade runs at depth 2.
            .AsNoTracking()
            .Where(entry => entry.DeliveryId == deliveryId)
            // Id breaks ties: entries written in one transaction share an instant.
            .OrderBy(entry => entry.OccurredAt)
            .ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken);
}
