
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Dashboard;

public sealed record DashboardConversation(
    DriverId DriverId,
    string DriverName,
    string Text,
    DateTimeOffset SentAt);
