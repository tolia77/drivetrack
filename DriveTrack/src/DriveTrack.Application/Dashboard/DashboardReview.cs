namespace DriveTrack.Application.Dashboard;

public sealed record DashboardReview(
    int Id,
    int Rating,
    string ClientName,
    string? DriverName,
    string Text,
    DateTimeOffset CreatedAt);
