namespace DriveTrack.Integration.Tests.Support;

internal static class TestConfiguration
{
    // Over the 32-byte minimum; startup aborts on a missing or short key.
    public const string JwtSigningKey = "drivetrack-tests-signing-key-0123456789-abcdefghij";

    public const string JwtIssuer = "DriveTrack.Tests";

    // Deliberately not the issuer, so swapping the two cannot pass unnoticed.
    public const string JwtAudience = "DriveTrack.Tests.Api";

    public const string AdminEmail = "admin@drivetrack.test";

    public const string AdminPassword = "Admin-Passw0rd";

    public const string AllowedOrigin = "https://app.drivetrack.test";

    public static Dictionary<string, string?> Defaults() => new(StringComparer.Ordinal)
    {
        ["Jwt:SigningKey"] = JwtSigningKey,
        ["Jwt:Issuer"] = JwtIssuer,
        ["Jwt:Audience"] = JwtAudience,
        ["Jwt:LifetimeMinutes"] = "60",
        ["Admin:Email"] = AdminEmail,
        ["Admin:Password"] = AdminPassword,
        ["Admin:FirstName"] = "Адміністратор",
        ["Admin:LastName"] = "Системи",
        ["Cors:AllowedOrigins:0"] = AllowedOrigin,
    };
}
