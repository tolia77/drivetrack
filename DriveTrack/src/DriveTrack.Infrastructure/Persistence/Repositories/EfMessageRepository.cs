using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Domain.Chat;
using DriveTrack.Domain.Drivers;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfMessageRepository(AppDbContext context) : IMessageRepository
{
    public async Task<IReadOnlyList<Message>> ListForDriverAsync(
        DriverId driverId,
        CancellationToken cancellationToken) =>
        await context.Messages
            .AsNoTracking()
            .Where(message => message.DriverId == driverId)
            // Id breaks ties: messages written in one transaction share an instant.
            .OrderBy(message => message.SentAt)
            .ThenBy(message => message.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Message>> ListLatestPerDriverAsync(
        int limit,
        CancellationToken cancellationToken) =>
        await context.Messages
            .AsNoTracking()
            // Newest per thread: no later message on the same driver, with id breaking same-instant ties.
            .Where(message => !context.Messages.Any(later =>
                later.DriverId == message.DriverId
                && (later.SentAt > message.SentAt
                    || (later.SentAt == message.SentAt && later.Id > message.Id))))
            .OrderByDescending(message => message.SentAt)
            .ThenByDescending(message => message.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public void Add(Message message) => context.Messages.Add(message);
}
