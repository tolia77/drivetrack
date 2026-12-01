
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Domain.Chat;

public sealed class Message
{
    public int Id { get; set; }

    public DriverId DriverId { get; set; }

    public UserId? SenderUserId { get; set; }

    public required string Text { get; set; }

    public DateTimeOffset SentAt { get; set; }
}
