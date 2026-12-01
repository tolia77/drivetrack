namespace DriveTrack.Application.Abstractions.Outbound;

public sealed record EmailMessage(string Recipient, string Subject, string Body);
