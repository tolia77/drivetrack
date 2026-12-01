
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Shifts;

public sealed record CreateShiftCommand(
    DriverId DriverId,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt);
