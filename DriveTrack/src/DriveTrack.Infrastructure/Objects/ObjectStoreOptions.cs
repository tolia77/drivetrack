namespace DriveTrack.Infrastructure.Objects;

/// <summary>
/// No default <see cref="ServiceUrl"/>: the SDK would fall back to Amazon S3. An absent key
/// disables the store; a present but blank one fails startup.
/// </summary>
public sealed class ObjectStoreOptions
{
    public const string SectionName = "ObjectStore";

    public const string ServiceUrlConfigurationKey = "ObjectStore:ServiceUrl";

    public const string BucketConfigurationKey = "ObjectStore:Bucket";

    public const string AccessKeyConfigurationKey = "ObjectStore:AccessKey";

    public const string SecretKeyConfigurationKey = "ObjectStore:SecretKey";

    public string ServiceUrl { get; set; } = string.Empty;

    // Garage's region, not an AWS one: SigV4 signs over it and a mismatch is an unexplained 403.
    public string Region { get; set; } = "garage";

    public string AccessKey { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    public string Bucket { get; set; } = string.Empty;
}