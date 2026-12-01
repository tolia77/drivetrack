
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Shifts;

public sealed record ListShiftsQuery(
    int Offset,
    int Limit,
    int? DriverId,
    string? Sort = null,
    bool Descending = false,
    string? Search = null,
    bool OpenOnly = false);

public enum ShiftSort
{
    Driver,

    StartedAt,

    EndedAt,
}
