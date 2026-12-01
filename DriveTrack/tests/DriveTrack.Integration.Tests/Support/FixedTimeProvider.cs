namespace DriveTrack.Integration.Tests.Support;

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    // Settable so "local day" rules can be tested in the fleet's zone rather than the build agent's.
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Local;

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone => Zone;
}
