using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Clients;

namespace DriveTrack.Application.Abstractions.Persistence;

public interface IClientRepository
{
    Task<Client?> GetByIdAsync(ClientId id, CancellationToken cancellationToken);

    /// <summary>Unpaged on purpose: the delivery form's client picker offers every client.</summary>
    Task<IReadOnlyList<Client>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Surname order by default; every order ends on the id so pages are stable.</summary>
    Task<Paged<ClientRow>> ListPageAsync(
        ListClientsQuery query,
        ClientSort? sort,
        CancellationToken cancellationToken);

    void Add(Client client);
}
