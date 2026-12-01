namespace DriveTrack.Application.Chat;

// SenderUserId and SenderName are null/empty once the sender's account is deleted; the
// unattributed label is localized in the UI.
public sealed record ChatMessage(
    int Id,
    int? SenderUserId,
    string SenderName,
    DateTimeOffset SentAt,
    string Text);
