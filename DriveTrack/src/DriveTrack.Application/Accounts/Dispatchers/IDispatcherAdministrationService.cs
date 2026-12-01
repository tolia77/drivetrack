using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Application.Accounts.Dispatchers;

public interface IDispatcherAdministrationService
{
    Task<DispatcherAccount> CreateAsync(
        CreateDispatcherCommand command,
        CancellationToken cancellationToken);

    Task<Common.Paging.Paged<DispatcherAccount>> ListAsync(
        ListDispatchersQuery query,
        CancellationToken cancellationToken);

    Task<DispatcherAccount> GetAsync(UserId userId, CancellationToken cancellationToken);

    Task<DispatcherAccount> UpdateAsync(
        UserId userId,
        UpdateDispatcherCommand command,
        CancellationToken cancellationToken);

    Task DeleteAsync(UserId userId, CancellationToken cancellationToken);
}
