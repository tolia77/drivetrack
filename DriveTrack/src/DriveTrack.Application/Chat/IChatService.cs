
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Chat;

public interface IChatService
{
    Task<IReadOnlyList<ChatThreadSummary>> ListThreadsAsync(CancellationToken cancellationToken);

    Task<ChatThread> GetThreadAsync(DriverId driverId, CancellationToken cancellationToken);

    Task<ChatMessage> SendAsync(SendMessageCommand command, CancellationToken cancellationToken);
}
