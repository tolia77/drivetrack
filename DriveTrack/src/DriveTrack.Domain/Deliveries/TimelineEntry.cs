
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Domain.Deliveries;

// Append-only: every property is get-only. The actor is snapshotted so the user can still be deleted.
public sealed class TimelineEntry
{
    public const int NoteMaximumLength = 1000;

    // First and last name (100 each) plus a space can exceed this, so the write path fits the name to it.
    public const int ActorDisplayNameMaximumLength = 200;

    // Measured trimmed, as the service stores it.
    public static bool NoteFits(string? note) =>
        note is null || note.Trim().Length <= NoteMaximumLength;

    public TimelineEntry(
        int deliveryId,
        UserId? actorUserId,
        string actorDisplayName,
        UserRole actorRole,
        DeliveryStatus? previousStatus,
        DeliveryStatus? newStatus,
        string? note,
        DateTimeOffset occurredAt)
    {
        DeliveryId = deliveryId;
        ActorUserId = actorUserId;
        ActorDisplayName = actorDisplayName;
        ActorRole = actorRole;
        PreviousStatus = previousStatus;
        NewStatus = newStatus;
        Note = note;
        OccurredAt = occurredAt;
    }

    public int Id { get; }

    public int DeliveryId { get; }

    public UserId? ActorUserId { get; }

    public string ActorDisplayName { get; }

    public UserRole ActorRole { get; }

    public DeliveryStatus? PreviousStatus { get; }

    public DeliveryStatus? NewStatus { get; }

    public string? Note { get; }

    public DateTimeOffset OccurredAt { get; }
}
