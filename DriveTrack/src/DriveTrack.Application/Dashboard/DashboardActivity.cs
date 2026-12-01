using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Dashboard;

public enum DashboardActivityKind
{
    Created,

    Comment,

    StatusChange,
}

public sealed record DashboardActivity(
    int Id,
    string ActorName,
    UserRole ActorRole,
    DashboardActivityKind Kind,
    DeliveryStatus? PreviousStatus,
    DeliveryStatus? NewStatus,
    string? Note,
    LocationView? Dropoff,
    DateTimeOffset OccurredAt);
