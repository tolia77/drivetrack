using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Notifications;

namespace DriveTrack.Application.Notifications;

public sealed record NotificationAttemptSummary(
    int Id,
    int DeliveryId,
    NotificationKind Kind,
    string Recipient,
    DateTimeOffset AttemptedAt,
    NotificationOutcome Outcome,
    string? Error);
