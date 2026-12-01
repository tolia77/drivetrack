using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Notifications;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Notifications;

namespace DriveTrack.Application.Abstractions.Persistence;

public interface INotificationAttemptRepository
{
    Task<Paged<NotificationAttempt>> ListAsync(
        ListNotificationAttemptsQuery query,
        NotificationSort? sort,
        CancellationToken cancellationToken);

    void Add(NotificationAttempt attempt);
}
