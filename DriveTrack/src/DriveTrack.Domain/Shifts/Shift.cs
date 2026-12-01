
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Domain.Shifts;

// No status column: open means EndedAt IS NULL, which is the filter of the partial unique index
// allowing one open shift per driver. Ending a shift is one-way.
public sealed class Shift
{
    public int Id { get; set; }

    public DriverId DriverId { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }
}
