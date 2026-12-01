using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries.Proof;

public sealed record ProofAssetView(int Id, ProofAssetKind Kind, string ContentType);
