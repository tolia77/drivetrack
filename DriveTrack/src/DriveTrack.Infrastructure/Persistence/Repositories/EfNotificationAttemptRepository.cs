using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Notifications;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfNotificationAttemptRepository(AppDbContext context) : INotificationAttemptRepository
{
    public Task<Paged<NotificationAttempt>> ListAsync(
        ListNotificationAttemptsQuery query,
        NotificationSort? sort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var descending = query.Descending;

        // Every order ends on id: an unordered OFFSET can repeat or skip rows, and attempts from one
        // commit share an instant. With no sort named the log reads newest first.
        return context.NotificationAttempts.AsNoTracking().ToPageAsync(
            rows => sort switch
            {
                NotificationSort.Delivery => rows.SortBy(attempt => attempt.DeliveryId, descending)
                    .ThenSortBy(attempt => attempt.Id, descending),
                NotificationSort.Kind => rows
                    .SortBy(ListQueries.Rank<NotificationAttempt, NotificationKind>(attempt => attempt.Kind), descending)
                    .ThenSortBy(attempt => attempt.Id, descending),
                NotificationSort.Recipient => rows.SortBy(attempt => attempt.Recipient, descending)
                    .ThenSortBy(attempt => attempt.Id, descending),
                NotificationSort.Outcome => rows
                    .SortBy(ListQueries.Rank<NotificationAttempt, NotificationOutcome>(attempt => attempt.Outcome), descending)
                    .ThenSortBy(attempt => attempt.Id, descending),
                NotificationSort.AttemptedAt => rows.SortBy(attempt => attempt.AttemptedAt, descending)
                    .ThenSortBy(attempt => attempt.Id, descending),
                _ => rows.SortBy(attempt => attempt.AttemptedAt, !descending)
                    .ThenSortBy(attempt => attempt.Id, !descending),
            },
            query.Offset,
            query.Limit,
            cancellationToken);
    }

    public void Add(NotificationAttempt attempt) => context.NotificationAttempts.Add(attempt);
}
