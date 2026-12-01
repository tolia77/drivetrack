using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Application.Accounts.Clients;

public interface IClientAdministrationService
{
    Task<Common.Paging.Paged<ClientAccount>> ListAsync(
        ListClientsQuery query,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ClientAccount>> ListAllAsync(CancellationToken cancellationToken);

    Task<ClientAccount> GetAsync(UserId userId, CancellationToken cancellationToken);

    Task<ClientAccount> UpdateAsync(
        UserId userId,
        UpdateClientCommand command,
        CancellationToken cancellationToken);

    Task DeleteAsync(UserId userId, CancellationToken cancellationToken);
}
