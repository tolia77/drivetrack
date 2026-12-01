using DriveTrack.Application.Common.Paging;

namespace DriveTrack.Application.Notifications;

public interface INotificationLogService
{
    Task<Common.Paging.Paged<NotificationAttemptSummary>> ListAsync(
        ListNotificationAttemptsQuery query,
        CancellationToken cancellationToken);
}
