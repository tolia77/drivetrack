
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Chat;

public sealed record ChatThread(
    DriverId DriverId,
    string DriverName,
    IReadOnlyList<ChatMessage> Messages);
