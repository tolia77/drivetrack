namespace DriveTrack.Application.Deliveries.Proof;

public static class ProofAssetRules
{
    public static readonly IReadOnlySet<string> AllowedContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "image/png",
            "image/jpeg",
            "image/webp",
        };

    public const long MaximumAssetBytes = 5L * 1024 * 1024;

    public const int MaximumPhotos = 5;

    // The signature plus the most photographs allowed, plus 64 KiB for the multipart frame and text fields.
    public const long MaximumRequestBytes = MaximumAssetBytes * (MaximumPhotos + 1) + (64 * 1024);

    public static bool IsAllowedContentType(string? contentType) =>
        contentType is not null && AllowedContentTypes.Contains(contentType.Trim());

    public static bool IsAllowedLength(long length) => length is > 0 and <= MaximumAssetBytes;
}
