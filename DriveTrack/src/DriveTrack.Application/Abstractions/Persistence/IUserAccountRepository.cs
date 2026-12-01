using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Abstractions.Persistence;

public interface IUserAccountRepository
{
    Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    Task<UserAccount?> GetByIdAsync(UserId id, CancellationToken cancellationToken);

    Task<UserAccount?> FindByClientIdAsync(ClientId clientId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserAccount>> ListByIdsAsync(
        IReadOnlyCollection<UserId> userIds,
        CancellationToken cancellationToken);

    Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken);

    Task<UserAccount> CreateAsync(
        NewUserAccount account,
        string password,
        UserRole role,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the whole account, not just the subtype row: a Driver account with no driver row could
    /// still sign in. The declared cascades remove the rest.
    /// </summary>
    Task DeleteAsync(UserId userId, CancellationToken cancellationToken);

    Task<bool> VerifyPasswordAsync(UserId userId, string password, CancellationToken cancellationToken);

    Task EnsureRoleAsync(UserRole role, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserAccount>> ListByRoleAsync(UserRole role, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserAccount>> ListByDriverIdsAsync(
        IReadOnlyCollection<DriverId> driverIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<UserAccount>> ListByClientIdsAsync(
        IReadOnlyCollection<ClientId> clientIds,
        CancellationToken cancellationToken);

    /// <summary>Null means no account; a stored null stamp is answered as the empty string.</summary>
    Task<string?> FindSecurityStampAsync(UserId userId, CancellationToken cancellationToken);

    /// <summary>Surname order by default; every order ends on the id so pages are stable.</summary>
    Task<Paged<UserAccount>> ListDispatchersAsync(
        ListDispatchersQuery query,
        DispatcherSort? sort,
        CancellationToken cancellationToken);

    Task UpdateNameAsync(
        UserId userId,
        string firstName,
        string lastName,
        CancellationToken cancellationToken);

    /// <summary>Runs Identity's password policy and rolls the security stamp, revoking older sessions.</summary>
    Task SetPasswordAsync(UserId userId, string password, CancellationToken cancellationToken);

    /// <summary>
    /// Assigns on the tracked entity: <see cref="SetPasswordAsync"/> spends the one UserManager update
    /// a unit of work may make. Must also write the user name: the unique index is on
    /// <c>normalized_user_name</c> (<c>email_index</c> is not unique), so that is the race backstop.
    /// </summary>
    Task SetEmailAsync(UserId userId, string email, CancellationToken cancellationToken);
}
