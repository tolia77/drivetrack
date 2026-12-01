namespace DriveTrack.Domain.Deliveries;

// Holds an opaque store key, never a URL: a URL would bypass the proof-visibility rule.
public sealed class ProofAsset
{
    public int Id { get; set; }

    public int ProofOfDeliveryId { get; set; }

    public ProofAssetKind Kind { get; set; }

    public required string StorageKey { get; set; }

    public required string ContentType { get; set; }
}
