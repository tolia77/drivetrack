namespace DriveTrack.Application.Abstractions.Outbound;

/// <summary>
/// Deliberately no URL or presign: every read passes an authenticated route. Callers mint keys, commit
/// the row, then write bytes, so a refused capture stores nothing. List and delete exist only for the
/// background sweep that reclaims objects no row names; no user-facing path deletes, so proofs stay
/// immutable to users.
/// </summary>
public interface IAssetStore
{
    string NewKey(string contentType);

    // Throws on failure (unlike IGeocoder): a capture must not succeed without its evidence.
    Task SaveAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    // Null when the object is missing, which the asset route turns into a 404.
    Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken);

    // Lazy because the store pages its listing; nothing is held open between pages. Throws if the
    // listing fails, so a caller never mistakes a partial listing for the whole.
    IAsyncEnumerable<StoredObject> ListAsync(string prefix, CancellationToken cancellationToken);

    // Idempotent: a key the store no longer holds counts as deleted. Other failures throw.
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}
