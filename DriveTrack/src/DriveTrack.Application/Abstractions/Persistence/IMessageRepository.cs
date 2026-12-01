using DriveTrack.Domain.Chat;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Abstractions.Persistence;

public interface IMessageRepository
{
    Task<IReadOnlyList<Message>> ListForDriverAsync(
        DriverId driverId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Message>> ListLatestPerDriverAsync(int limit, CancellationToken cancellationToken);

    void Add(Message message);
}
