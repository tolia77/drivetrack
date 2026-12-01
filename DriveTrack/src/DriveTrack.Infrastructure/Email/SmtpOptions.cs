namespace DriveTrack.Infrastructure.Email;

/// <summary>
/// Bound from the Smtp section. A blank <see cref="Host"/> is valid: the system runs and sends no
/// mail, recording failed attempts instead of refusing to start.
/// </summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public const string PortConfigurationKey = "Smtp:Port";

    public const string UseStartTlsConfigurationKey = "Smtp:UseStartTls";

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 587;

    public bool UseStartTls { get; set; }

    public string User { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string FromAddress { get; set; } = "no-reply@drivetrack.local";

    public string FromName { get; set; } = "DriveTrack";
}