namespace DriveTrack.Application.Deliveries.Proof;

/// <summary>Listed = Kept + Deleted + Failures.Count.</summary>
public sealed record ProofAssetSweepResult(
    int Listed,
    int Kept,
    int Deleted,
    IReadOnlyList<ProofAssetDeleteFailure> Failures);

public sealed record ProofAssetDeleteFailure(string Key, Exception Exception);
