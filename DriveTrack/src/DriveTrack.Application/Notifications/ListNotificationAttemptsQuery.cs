namespace DriveTrack.Application.Notifications;

public sealed record ListNotificationAttemptsQuery(
    int Offset,
    int Limit,
    string? Sort = null,
    bool Descending = false);

public enum NotificationSort
{
    Delivery,

    Kind,

    Recipient,

    Outcome,

    AttemptedAt,
}
