namespace DriveTrack.Infrastructure.SideEffects;

/// <summary>Not bound from configuration; exists so tests can shorten the deadline.</summary>
public sealed class DeliverySideEffectWorkerOptions
{
    public TimeSpan JobTimeout { get; set; } = TimeSpan.FromMinutes(2);
}
