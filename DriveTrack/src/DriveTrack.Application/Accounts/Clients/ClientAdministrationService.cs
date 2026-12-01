using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Accounts.Profile;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using FluentValidation;

namespace DriveTrack.Application.Accounts.Clients;

public sealed class ClientAdministrationService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    IValidator<ClientAccountState> stateValidator,
    IValidator<ListClientsQuery> listValidator) : IClientAdministrationService
{
    public async Task<Paged<ClientAccount>> ListAsync(
        ListClientsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        accessGuard.RequireRole(UserRole.Dispatcher);

        await listValidator.EnsureValidAsync(query, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var page = await unitOfWork.Clients.ListPageAsync(
            query,
            ListSort.Parse<ClientSort>(query.Sort),
            cancellationToken);

        return page.Map(row => new ClientAccount(
            row.Client.UserId,
            row.Client.Id,
            row.FirstName,
            row.LastName,
            row.Email,
            row.Client.PhoneNumber));
    }

    public async Task<IReadOnlyList<ClientAccount>> ListAllAsync(CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        accessGuard.RequireRole(UserRole.Dispatcher);

        var accounts = await unitOfWork.Users.ListByRoleAsync(UserRole.Client, cancellationToken);
        var clients = await unitOfWork.Clients.ListAsync(cancellationToken);

        var byUser = clients.ToDictionary(client => client.UserId);

        return
        [
            .. accounts
                // A client without its client row is a broken invariant; GetAsync reports it.
                .Where(account => byUser.ContainsKey(account.Id))
                .Select(account => Map(account, byUser[account.Id])),
        ];
    }

    public async Task<ClientAccount> GetAsync(UserId userId, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireRole(UserRole.Dispatcher);

        var client = await LoadClientAsync(unitOfWork, account, userId, cancellationToken);

        return Map(account!, client);
    }

    public async Task<ClientAccount> UpdateAsync(
        UserId userId,
        UpdateClientCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireRole(UserRole.Admin);

        var client = await LoadClientAsync(unitOfWork, account, userId, cancellationToken);

        // Validate the merged row, trimmed before validation so the validator sees what will be stored.
        // Passwords are not trimmed: surrounding spaces are part of a password.
        var merged = new ClientAccountState(
            Trim(command.FirstName.Or(account!.FirstName)),
            Trim(command.LastName.Or(account.LastName)),
            Trim(command.PhoneNumber.Or(client.PhoneNumber)),

            command.Password.HasValue ? command.Password.Value : null,

            Trim(command.Email.Or(account.Email)));

        await stateValidator.EnsureValidAsync(merged, cancellationToken);

        var firstName = merged.FirstName!;
        var lastName = merged.LastName!;

        await unitOfWork.Users.UpdateNameAsync(userId, firstName, lastName, cancellationToken);

        client.PhoneNumber = merged.PhoneNumber!;

        if (merged.Password is not null)
        {
            await unitOfWork.Users.SetPasswordAsync(userId, merged.Password, cancellationToken);
        }

        // Last of the writes: SetPasswordAsync above is the one Identity update call on this tracked row.
        var email = await EmailChange.ApplyAsync(unitOfWork, account, merged.Email!, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        return new ClientAccount(
            account.Id,
            client.Id,
            firstName,
            lastName,
            email,
            client.PhoneNumber);
    }

    public async Task DeleteAsync(UserId userId, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireRole(UserRole.Admin);

        RequireClient(account, userId);

        // Delete the user, not the client row; the FK cascade removes the client row and its dependents.
        await unitOfWork.Users.DeleteAsync(userId, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);
    }

    private static string? Trim(string? value) => value?.Trim();

    private static ClientAccount Map(UserAccount account, Client client) =>
        new(
            account.Id,
            client.Id,
            account.FirstName,
            account.LastName,
            account.Email,
            client.PhoneNumber);

    private static void RequireClient(UserAccount? account, UserId userId)
    {
        if (account is null || account.Role != UserRole.Client)
        {
            throw new NotFoundException(
                ErrorCode.COMMON_NOT_FOUND,
                "No client exists with user id " + userId + ".");
        }
    }

    private static async Task<Client> LoadClientAsync(
        IUnitOfWork unitOfWork,
        UserAccount? account,
        UserId userId,
        CancellationToken cancellationToken)
    {
        RequireClient(account, userId);

        var client = account!.ClientId is { } clientId
            ? await unitOfWork.Clients.GetByIdAsync(clientId, cancellationToken)
            : null;

        if (client is null)
        {
            throw new InvalidOperationException(
                "User " + userId.Value.ToString(CultureInfo.InvariantCulture)
                    + " holds role Client with no client row. Exactly one is required.");
        }

        return client;
    }
}
