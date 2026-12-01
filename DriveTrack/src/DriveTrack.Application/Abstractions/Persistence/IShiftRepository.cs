using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Shifts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Shifts;

namespace DriveTrack.Application.Abstractions.Persistence;

/// <summary>Open means <see cref="Shift.EndedAt"/> IS NULL, the same predicate <c>IX_Shifts_DriverId_Open</c> filters on.</summary>
public interface IShiftRepository
{
    Task<Shift?> GetByIdAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// A pre-check for a friendly error only: two racing requests both find nothing here, and the
    /// unique index refuses the second insert.
    /// </summary>
    Task<Shift?> FindOpenAsync(DriverId driverId, CancellationToken cancellationToken);

    /// <summary>
    /// Half-open <c>[start, end ?? now)</c>: an open shift runs until <paramref name="now"/> only, and
    /// touching windows do not overlap. A friendly pre-check, not a race-proof rule.
    /// </summary>
    Task<bool> AnyOverlappingAsync(
        DriverId driverId,
        DateTimeOffset start,
        DateTimeOffset? end,
        int? excludingId,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    Task<Paged<ShiftRow>> ListAsync(
        DriverId? driverId,
        ListShiftsQuery query,
        ShiftSort? sort,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DriverId>> ListOpenDriverIdsAsync(CancellationToken cancellationToken);

    Task<DateTimeOffset?> FindEarliestOpenStartAsync(CancellationToken cancellationToken);

    void Add(Shift shift);

    void Remove(Shift shift);
}
