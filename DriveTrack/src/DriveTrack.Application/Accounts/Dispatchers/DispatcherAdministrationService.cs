using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using FluentValidation;

namespace DriveTrack.Application.Accounts.Dispatchers;

public sealed class DispatcherAdministrationService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    IValidator<CreateDispatcherCommand> createValidator,
    IValidator<DispatcherAccountState> stateValidator,
    IValidator<ListDispatchersQuery> listValidator) : IDispatcherAdministrationService
{
    public async Task<DispatcherAccount> CreateAsync(
        CreateDispatcherCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        accessGuard.RequireRole(UserRole.Admin);

        // Trim before validating so the validator judges the stored value. Passwords are never trimmed.
        var trimmed = command with
        {
            FirstName = command.FirstName?.Trim(),
            LastName = command.LastName?.Trim(),
            Email = command.Email?.Trim(),
        };

        await createValidator.EnsureValidAsync(trimmed, cancellationToken);

        var email = trimmed.Email!;

        // Friendly pre-check; the unique user_name_index (UserName = Email) is the race backstop, also a 409.
        if (await unitOfWork.Users.EmailExistsAsync(email, cancellationToken))
        {
            throw new ConflictException(
                ErrorCode.AUTH_EMAIL_ALREADY_IN_USE,
                "An account already exists for the submitted email address.");
        }

        var account = await unitOfWork.Users.CreateAsync(
            new NewUserAccount(trimmed.FirstName!, trimmed.LastName!, email),
            trimmed.Password!,
            UserRole.Dispatcher,
            cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        return Map(account);
    }

    public async Task<Paged<DispatcherAccount>> ListAsync(
        ListDispatchersQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        accessGuard.RequireRole(UserRole.Admin);

        await listValidator.EnsureValidAsync(query, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var accounts = await unitOfWork.Users.ListDispatchersAsync(
            query,
            ListSort.Parse<DispatcherSort>(query.Sort),
            cancellationToken);

        return accounts.Map(Map);
    }

    public async Task<DispatcherAccount> GetAsync(UserId userId, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireRole(UserRole.Admin);

        RequireDispatcher(account, userId);

        return Map(account!);
    }

    public async Task<DispatcherAccount> UpdateAsync(
        UserId userId,
        UpdateDispatcherCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireRole(UserRole.Admin);

        RequireDispatcher(account, userId);

        // Trimmed as merged so the validator judges the stored value.
        var merged = new DispatcherAccountState(
            command.FirstName.Or(account!.FirstName)?.Trim(),
            command.LastName.Or(account.LastName)?.Trim(),
            command.Password.HasValue ? command.Password.Value : null);

        await stateValidator.EnsureValidAsync(merged, cancellationToken);

        var firstName = merged.FirstName!;
        var lastName = merged.LastName!;

        await unitOfWork.Users.UpdateNameAsync(userId, firstName, lastName, cancellationToken);

        if (merged.Password is not null)
        {
            await unitOfWork.Users.SetPasswordAsync(userId, merged.Password, cancellationToken);
        }

        await unitOfWork.CommitAsync(cancellationToken);

        return new DispatcherAccount(account.Id, firstName, lastName, account.Email);
    }

    public async Task DeleteAsync(UserId userId, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireRole(UserRole.Admin);

        RequireDispatcher(account, userId);

        await unitOfWork.Users.DeleteAsync(userId, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);
    }

    private static DispatcherAccount Map(UserAccount account) =>
        new(account.Id, account.FirstName, account.LastName, account.Email);

    // Any non-dispatcher id answers as absent, so this surface never discloses which ids exist.
    private static void RequireDispatcher(UserAccount? account, UserId userId)
    {
        if (account is null || account.Role != UserRole.Dispatcher)
        {
            throw new NotFoundException(
                ErrorCode.COMMON_NOT_FOUND,
                "No dispatcher exists with user id " + userId + ".");
        }
    }
}
