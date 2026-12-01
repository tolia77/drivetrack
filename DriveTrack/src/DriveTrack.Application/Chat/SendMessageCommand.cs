
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Chat;

public sealed record SendMessageCommand(DriverId DriverId, string? Text);
