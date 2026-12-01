using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfClientRepository(AppDbContext context) : IClientRepository
{
    public Task<Client?> GetByIdAsync(ClientId id, CancellationToken cancellationToken) =>
        context.Clients.FirstOrDefaultAsync(client => client.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Client>> ListAsync(CancellationToken cancellationToken) =>
        await context.Clients
            .OrderBy(client => client.Id)
            .ToListAsync(cancellationToken);

    public async Task<Paged<ClientRow>> ListPageAsync(
        ListClientsQuery query,
        ClientSort? sort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // (int)(object) is the one translatable spelling of the integer behind a typed id.
        var rows = context.Clients
            .AsNoTracking()
            .Join(
                context.Users,
                client => (int)(object)client.UserId,
                user => user.Id,
                (client, user) => new Row
                {
                    Client = client,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    Email = user.Email ?? string.Empty,
                });

        var descending = query.Descending;

        var page = await rows.ToPageAsync(
            filtered => sort switch
            {
                ClientSort.FirstName => filtered.SortBy(row => row.FirstName, descending)
                    .ThenSortBy(row => row.Client.Id, descending),
                ClientSort.Email => filtered.SortBy(row => row.Email, descending)
                    .ThenSortBy(row => row.Client.Id, descending),
                ClientSort.PhoneNumber => filtered.SortBy(row => row.Client.PhoneNumber, descending)
                    .ThenSortBy(row => row.Client.Id, descending),

                _ => filtered.SortBy(row => row.LastName, descending)
                    .ThenSortBy(row => row.FirstName, descending)
                    .ThenSortBy(row => row.Client.Id, descending),
            },
            query.Offset,
            query.Limit,
            cancellationToken);

        return page.Map(row => new ClientRow(row.Client, row.FirstName, row.LastName, row.Email));
    }

    public void Add(Client client) => context.Clients.Add(client);

    // Populated by an object initializer so EF can translate queries over it.
    private sealed class Row
    {
        public Client Client { get; init; } = null!;

        public string FirstName { get; init; } = string.Empty;

        public string LastName { get; init; } = string.Empty;

        public string Email { get; init; } = string.Empty;
    }
}
