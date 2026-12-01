namespace DriveTrack.Infrastructure.Identity;

// No usable committed defaults for the key: a signing key with a fallback is one everyone knows.
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public const string SigningKeyConfigurationKey = "Jwt:SigningKey";

    // 256 bits: the handler refuses shorter HMAC-SHA256 keys at first use, so startup checks it.
    public const int MinimumSigningKeyBytes = 32;

    public const string LifetimeMinutesConfigurationKey = "Jwt:LifetimeMinutes";

    public string SigningKey { get; set; } = string.Empty;

    public string Issuer { get; set; } = "DriveTrack";

    public string Audience { get; set; } = "DriveTrack";

    public int LifetimeMinutes { get; set; } = 60;
}
