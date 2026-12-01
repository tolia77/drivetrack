namespace DriveTrack.Application.Abstractions.Outbound;

/// <summary>
/// Deliberately no URL, presign or delete: every read passes an authenticated route, and proofs are
/// immutable. Callers mint keys, commit the row, then write bytes, so a refused capture stores nothing.
/// </summary>
public interface IAssetStore
{
    string NewKey(string contentType);

    // Throws on failure (unlike IGeocoder): a capture must not succeed without its evidence.
    Task SaveAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    // Null when the object is missing, which the asset route turns into a 404.
    Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken);
}
