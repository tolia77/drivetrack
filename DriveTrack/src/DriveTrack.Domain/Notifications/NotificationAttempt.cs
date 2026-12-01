namespace DriveTrack.Domain.Notifications;

public sealed class NotificationAttempt
{
    public int Id { get; set; }

    public int DeliveryId { get; set; }

    public NotificationKind Kind { get; set; }

    public required string Recipient { get; set; }

    public DateTimeOffset AttemptedAt { get; set; }

    public NotificationOutcome Outcome { get; set; }

    public string? Error { get; set; }
}
