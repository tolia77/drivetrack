using DriveTrack.Application.Common;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Dashboard;

public sealed record DashboardView(
    string FirstName,
    DateTimeOffset LocalNow,
    int Pending,
    int InTransit,
    int Overdue,
    int UnassignedOpen,
    int DeliveredToday,
    int DeliveredTodayWithProof,
    int DriversOnDuty,
    int DriversTotal,
    DateTimeOffset? FirstOpenShiftStartedAt,
    IReadOnlyList<DashboardDelivery> Today,
    IReadOnlyList<DashboardDriver> Drivers,
    IReadOnlyList<DashboardActivity> Activity,
    IReadOnlyList<DashboardConversation>? Conversations,
    IReadOnlyList<DashboardVehicle> Vehicles,
    IReadOnlyList<DashboardReview> Reviews)
{
    public int Open => Pending + InTransit;
}
