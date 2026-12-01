using DriveTrack.Application.Common;
using DriveTrack.Domain.Shifts;

namespace DriveTrack.Application.Shifts;

/// <summary>
/// <c>EndedAt</c> is <c>Optional&lt;DateTimeOffset&gt;</c>, not nullable, so a closed shift can never be
/// reopened. No driver: moving a shift could slip it past the open-shift index.
/// </summary>
public sealed record UpdateShiftCommand(
    Optional<DateTimeOffset> StartedAt,
    Optional<DateTimeOffset> EndedAt)
{
    /// <summary>Validate this merged state, not the payload, or two harmless halves can form a backwards window.</summary>
    internal ShiftState MergedOnto(Shift shift)
    {
        ArgumentNullException.ThrowIfNull(shift);

        return new ShiftState(
            StartedAt.Or(shift.StartedAt),
            EndedAt.HasValue ? EndedAt.Value : shift.EndedAt);
    }
}
