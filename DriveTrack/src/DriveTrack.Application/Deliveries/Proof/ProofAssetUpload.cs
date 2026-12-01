using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries.Proof;

// Length is declared, not measured: the stream is forward-only and measuring it would consume it.
public sealed record ProofAssetUpload(
    ProofAssetKind Kind,
    string? ContentType,
    long Length,
    Stream Content);
