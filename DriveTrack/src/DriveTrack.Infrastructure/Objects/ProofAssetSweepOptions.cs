namespace DriveTrack.Infrastructure.Objects;

/// <summary>
/// Bound from the <c>ProofAssetSweep</c> section (e.g. <c>ProofAssetSweep__Interval=12:00:00</c>); each
/// value is a TimeSpan. Unused when no object store is configured, since the sweep is not registered.
/// </summary>
public sealed class ProofAssetSweepOptions
{
    public const string SectionName = "ProofAssetSweep";

    public const string GraceConfigurationKey = "ProofAssetSweep:Grace";

    public const string IntervalConfigurationKey = "ProofAssetSweep:Interval";

    public const string FirstRunDelayConfigurationKey = "ProofAssetSweep:FirstRunDelay";

    // Absorbs clock skew between app and node, and a listing that races a capture's own clean-up.
    public TimeSpan Grace { get; set; } = TimeSpan.FromHours(1);

    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(24);

    public TimeSpan FirstRunDelay { get; set; } = TimeSpan.FromMinutes(1);
}
