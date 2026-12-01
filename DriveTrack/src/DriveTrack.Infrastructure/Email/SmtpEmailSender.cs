using System.Net;
using System.Net.Mail;
using DriveTrack.Application.Abstractions.Outbound;
using Microsoft.Extensions.Options;

namespace DriveTrack.Infrastructure.Email;

/// <summary>Throws on failure; DeliverySideEffectRunner records the attempt.</summary>
internal sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    private readonly SmtpOptions _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            // Throw, so the runner records a failed attempt instead of a phantom delivery.
            throw new InvalidOperationException(
                $"No mail relay is configured. Set the '{SmtpOptions.SectionName}__Host' "
                    + "environment variable (see .env.example) before expecting a notification to "
                    + "be delivered.");
        }

        // A client per message: SmtpClient is not safe for concurrent sends.
        using var client = new SmtpClient(_options.Host, _options.Port)
        {
            // EnableSsl means STARTTLS on a submission port.
            EnableSsl = _options.UseStartTls,
        };

        if (!string.IsNullOrWhiteSpace(_options.User))
        {
            // Empty credentials would be a failed AUTH rather than no AUTH.
            client.Credentials = new NetworkCredential(_options.User, _options.Password);
        }

        using var mail = new MailMessage
        {
            From = new MailAddress(_options.FromAddress, _options.FromName),
            Subject = message.Subject,
            Body = message.Body,
            IsBodyHtml = false,
        };

        mail.To.Add(message.Recipient);

        await client.SendMailAsync(mail, cancellationToken);
    }
}
