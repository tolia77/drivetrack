using System.Runtime.CompilerServices;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Infrastructure.Objects;

/// <summary>
/// ServiceURL, ForcePathStyle and AuthenticationRegion must all be set for Garage; any AWS default
/// yields an unexplained 403 (wrong endpoint, unresolvable bucket host, or SigV4 region mismatch).
/// </summary>
internal sealed class GarageAssetStore : IAssetStore, IDisposable
{
    private readonly ObjectStoreOptions _options;
    private readonly IAmazonS3? _client;

    public GarageAssetStore(IOptions<ObjectStoreOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;

        // No client rather than one pointed at the SDK's default Amazon host.
        if (string.IsNullOrWhiteSpace(_options.ServiceUrl))
        {
            return;
        }

        var configuration = new AmazonS3Config
        {
            ServiceURL = _options.ServiceUrl,
            ForcePathStyle = true,
            AuthenticationRegion = _options.Region,
        };

        _client = new AmazonS3Client(
            new BasicAWSCredentials(_options.AccessKey, _options.SecretKey),
            configuration);
    }

    public string NewKey(string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        // Fail before a transaction commits a row naming a key that can never be written.
        Configured();

        // A GUID so keys disclose nothing and cannot be guessed. The extension is cosmetic.
        return "proof/" + Guid.NewGuid().ToString("N") + ExtensionFor(contentType);
    }

    public async Task SaveAsync(
        string key,
        Stream content,
        string contentType,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        var client = Configured();

        // Buffered (size already capped by validation) so Garage gets a plain signed body of known length.
        using var buffer = new MemoryStream();

        await content.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;

        var request = new PutObjectRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            InputStream = buffer,
            ContentType = contentType,
            UseChunkEncoding = false,
        };

        // Deliberately not caught: a failed save must fail the capture.
        await client.PutObjectAsync(request, cancellationToken);
    }

    public async Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var client = Configured();

        try
        {
            var response = await client.GetObjectAsync(
                new GetObjectRequest { BucketName = _options.Bucket, Key = key },
                cancellationToken);

            // Not disposed: that would close the returned stream. The caller owns it.
            return response.ResponseStream;
        }
        catch (AmazonS3Exception failure) when (IsMissing(failure))
        {
            // The row can outlive its object; the caller maps null to 404. Other failures throw.
            return null;
        }
    }

    public async IAsyncEnumerable<StoredObject> ListAsync(
        string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        var client = Configured();

        string? continuation = null;

        do
        {
            // ListObjectsV2, which Garage implements and the key's read grant covers.
            var response = await client.ListObjectsV2Async(
                new ListObjectsV2Request
                {
                    BucketName = _options.Bucket,
                    Prefix = prefix,
                    ContinuationToken = continuation,
                },
                cancellationToken);

            foreach (var entry in response.S3Objects ?? [])
            {
                yield return new StoredObject(entry.Key, InstantOf(entry.LastModified));
            }

            if (response.IsTruncated != true)
            {
                continuation = null;
            }
            else if (string.IsNullOrEmpty(response.NextContinuationToken))
            {
                // Ending here would pass a partial listing off as the whole; looping would repeat page one.
                throw new InvalidOperationException(
                    $"The object store marked a listing of '{prefix}' as truncated but gave no "
                        + "continuation token, so the rest of it cannot be read.");
            }
            else
            {
                continuation = response.NextContinuationToken;
            }
        }
        while (continuation is not null);
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var client = Configured();

        try
        {
            // S3 answers 204 for a missing key already; the catch covers a node that answers 404 instead.
            await client.DeleteObjectAsync(
                new DeleteObjectRequest { BucketName = _options.Bucket, Key = key },
                cancellationToken);
        }
        catch (AmazonS3Exception failure) when (IsMissingKey(failure))
        {
            // Already gone is what the caller wanted.
        }
    }

    public void Dispose() => _client?.Dispose();

    private IAmazonS3 Configured() =>
        _client ?? throw new InvalidOperationException(
            $"No object store is configured. Set the '{ObjectStoreOptions.SectionName}__ServiceUrl' "
                + "environment variable (see .env.example) before capturing a proof of delivery.");

    // Status covers responses whose error document is missing or malformed.
    // Narrower than IsMissing: a NoSuchBucket 404 is a misconfiguration, never a successful delete.
    private static bool IsMissingKey(AmazonS3Exception failure) =>
        string.Equals(failure.ErrorCode, "NoSuchKey", StringComparison.Ordinal)
        || (failure.StatusCode == System.Net.HttpStatusCode.NotFound
            && string.IsNullOrEmpty(failure.ErrorCode));

    private static bool IsMissing(AmazonS3Exception failure) =>
        failure.StatusCode == System.Net.HttpStatusCode.NotFound
        || string.Equals(failure.ErrorCode, "NoSuchKey", StringComparison.Ordinal);

    // An undated entry counts as brand new, so no age-based sweep ever reclaims it. A date without a
    // kind is the wire's UTC, not this machine's local time.
    private static DateTimeOffset InstantOf(DateTime? value) => value switch
    {
        null => DateTimeOffset.MaxValue,
        { Kind: DateTimeKind.Unspecified } unspecified => new DateTimeOffset(unspecified, TimeSpan.Zero),
        { } known => new DateTimeOffset(known.ToUniversalTime(), TimeSpan.Zero),
    };

    private static string ExtensionFor(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/webp" => ".webp",
        _ => string.Empty,
    };
}
