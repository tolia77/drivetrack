using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;

namespace DriveTrack.Application.Deliveries.Proof;

public sealed record CaptureProofCommand(
    string? RecipientName,
    LocationInput? CaptureLocation,
    IReadOnlyList<ProofAssetUpload>? Assets);
