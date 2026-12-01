using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Dashboard;

public sealed record DashboardDelivery(
    int Id,
    DateTimeOffset? WindowEarliestAt,
    DateTimeOffset? WindowLatestAt,
    LocationView Dropoff,
    string? DriverName,
    bool IsOverdue,
    DeliveryStatus Status);
