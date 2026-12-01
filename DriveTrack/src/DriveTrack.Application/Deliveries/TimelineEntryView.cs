using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries;

// The schema makes the actor name non-null, so a null ActorName always means withheld from this viewer.
public sealed record TimelineEntryView(
    int Id,
    string? ActorName,
    UserRole ActorRole,
    DeliveryStatus? PreviousStatus,
    DeliveryStatus? NewStatus,
    string? Note,
    DateTimeOffset OccurredAt);
