namespace DriveTrack.Application.Abstractions.Outbound;

public interface IEmailSender
{
    // Throws rather than returning false: the caller records the attempt, and must tell sent from not sent.
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
