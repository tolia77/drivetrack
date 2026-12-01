
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Shifts;

public sealed record ShiftSummary(
    int Id,
    DriverId DriverId,
    string DriverName,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    bool IsOpen);
