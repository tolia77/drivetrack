using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Accounts.Profile;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using FluentValidation;

namespace DriveTrack.Application.Accounts;

public sealed class UserService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    IAccessTokenIssuer accessTokenIssuer,
    IValidator<RegisterClientCommand> registerValidator,
    IValidator<SignInCommand> signInValidator,
    IValidator<ProfileState> profileValidator,
    IValidator<ChangePasswordCommand> passwordValidator,
    IValidator<ChangeEmailCommand> emailValidator) : IUserService
{
    public async Task<AuthenticatedSession> RegisterClientAsync(
        RegisterClientCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Trimmed before validation so the validator judges the stored strings. Passwords are not
        // trimmed: their spaces are part of them.
        var trimmed = command with
        {
            FirstName = Trim(command.FirstName),
            LastName = Trim(command.LastName),
            Email = Trim(command.Email),
            PhoneNumber = Trim(command.PhoneNumber),
        };

        await registerValidator.EnsureValidAsync(trimmed, cancellationToken);

        var email = trimmed.Email!;

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        // Race backstop: the unique index on the normalized user name (= email) also yields a 409.
        if (await unitOfWork.Users.EmailExistsAsync(email, cancellationToken))
        {
            throw new ConflictException(
                ErrorCode.AUTH_EMAIL_ALREADY_IN_USE,
                "An account already exists for the submitted email address.");
        }

        var account = await unitOfWork.Users.CreateAsync(
            new NewUserAccount(trimmed.FirstName!, trimmed.LastName!, email),
            trimmed.Password!,
            UserRole.Client,
            cancellationToken);

        var client = new Client
        {
            UserId = account.Id,
            PhoneNumber = trimmed.PhoneNumber!,
        };

        unitOfWork.Clients.Add(client);

        // Read inside the transaction: CreateAsync has already flushed the user row.
        var securityStamp = await unitOfWork.Users.FindSecurityStampAsync(account.Id, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        // The client key is assigned by the commit above.
        var registered = account with { ClientId = client.Id };

        return Session(registered, securityStamp);
    }

    public async Task<AuthenticatedSession> SignInAsync(
        SignInCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await signInValidator.EnsureValidAsync(command, cancellationToken);

        // Every path caps password length, so a longer one cannot match. Refused before the
        // deliberately slow hasher because this endpoint is anonymous.
        if (command.Password!.Length > RegisterClientCommandValidator.PasswordMaximumLength)
        {
            throw InvalidCredentials();
        }

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.FindByEmailAsync(command.Email!.Trim(), cancellationToken);

        // Same answer for unknown address and wrong password, to prevent account enumeration.
        if (account is null)
        {
            throw InvalidCredentials();
        }

        if (!await unitOfWork.Users.VerifyPasswordAsync(account.Id, command.Password!, cancellationToken))
        {
            throw InvalidCredentials();
        }

        var securityStamp = await unitOfWork.Users.FindSecurityStampAsync(account.Id, cancellationToken);

        return Session(account, securityStamp);
    }

    public async Task<UserProfile> GetProfileAsync(UserId userId, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireSelf(userId);

        if (account is null)
        {
            throw NotFoundException.For("user", userId.Value);
        }

        var licenseNumber = await LicenseNumberAsync(unitOfWork, account, cancellationToken);
        var client = await ClientOrNullAsync(unitOfWork, account, cancellationToken);

        return new UserProfile(
            account.Id,
            account.FirstName,
            account.LastName,
            account.Email,
            account.Role,
            licenseNumber,
            client?.PhoneNumber);
    }

    public async Task<UserProfile> UpdateProfileAsync(
        UserId userId,
        UpdateProfileCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        // Must be called in this method's own body: GuardCoverageTests reads the IL.
        accessGuard.RequireSelf(userId);

        if (account is null)
        {
            throw NotFoundException.For("user", userId.Value);
        }

        var licenseNumber = await LicenseNumberAsync(unitOfWork, account, cancellationToken);
        var client = await ClientOrNullAsync(unitOfWork, account, cancellationToken);

        // The merged record is validated, trimmed as it is merged, so an absent field means "left alone".
        // A caller with no client row falls back to null, so a phone number they sent is refused.
        var merged = new ProfileState(
            Trim(command.FirstName.Or(account.FirstName)),
            Trim(command.LastName.Or(account.LastName)),
            Trim(command.PhoneNumber.Or(client?.PhoneNumber)),
            client is not null);

        await profileValidator.EnsureValidAsync(merged, cancellationToken);

        var firstName = merged.FirstName!;
        var lastName = merged.LastName!;

        await unitOfWork.Users.UpdateNameAsync(userId, firstName, lastName, cancellationToken);

        if (client is not null)
        {
            client.PhoneNumber = merged.PhoneNumber!;
        }

        await unitOfWork.CommitAsync(cancellationToken);

        return new UserProfile(
            account.Id,
            firstName,
            lastName,
            account.Email,
            account.Role,
            licenseNumber,
            client?.PhoneNumber);
    }

    public async Task ChangePasswordAsync(
        UserId userId,
        ChangePasswordCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireSelf(userId);

        if (account is null)
        {
            throw NotFoundException.For("user", userId.Value);
        }

        await passwordValidator.EnsureValidAsync(command, cancellationToken);

        // Never trimmed: spaces are part of a password.
        if (!await unitOfWork.Users.VerifyPasswordAsync(
                userId, command.CurrentPassword!, cancellationToken))
        {
            // 422, not 401: a 401 would be read as an expired session and sign the caller out.
            // Qualified because FluentValidation has its own ValidationException.
            throw new Common.Errors.ValidationException(
                ErrorCode.AUTH_CURRENT_PASSWORD_INCORRECT,
                "The current password offered with a password change does not match the stored hash.",
                []);
        }

        await unitOfWork.Users.SetPasswordAsync(userId, command.NewPassword!, cancellationToken);

        // SetPasswordAsync clears the stored hash before computing the new one, so a refusal must
        // leave without committing.
        await unitOfWork.CommitAsync(cancellationToken);
    }

    public async Task<UserProfile> ChangeEmailAsync(
        UserId userId,
        ChangeEmailCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        accessGuard.RequireSelf(userId);

        if (account is null)
        {
            throw NotFoundException.For("user", userId.Value);
        }

        // Trimmed before validation so the validator judges the stored string.
        var requested = command with { Email = Trim(command.Email) };

        await emailValidator.EnsureValidAsync(requested, cancellationToken);

        var licenseNumber = await LicenseNumberAsync(unitOfWork, account, cancellationToken);
        var client = await ClientOrNullAsync(unitOfWork, account, cancellationToken);

        var email = await EmailChange.ApplyAsync(
            unitOfWork, account, requested.Email!, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        return new UserProfile(
            account.Id,
            account.FirstName,
            account.LastName,
            email,
            account.Role,
            licenseNumber,
            client?.PhoneNumber);
    }

    private static string? Trim(string? value) => value?.Trim();

    private static async Task<string?> LicenseNumberAsync(
        IUnitOfWork unitOfWork,
        UserAccount account,
        CancellationToken cancellationToken)
    {
        if (account.Role != UserRole.Driver || account.DriverId is not { } driverId)
        {
            return null;
        }

        var driver = await unitOfWork.Drivers.GetByIdAsync(driverId, cancellationToken);

        return driver?.LicenseNumber;
    }

    private static async Task<Client?> ClientOrNullAsync(
        IUnitOfWork unitOfWork,
        UserAccount account,
        CancellationToken cancellationToken)
    {
        if (account.ClientId is not { } clientId)
        {
            return null;
        }

        return await unitOfWork.Clients.GetByIdAsync(clientId, cancellationToken);
    }

    private static ForbiddenException InvalidCredentials() =>
        new(ErrorCode.AUTH_INVALID_CREDENTIALS, "Sign-in was refused: unknown email or wrong password.");

    private AuthenticatedSession Session(UserAccount account, string? securityStamp) =>
        new(
            account.Id,
            account.FirstName,
            account.LastName,
            account.Email,
            account.Role,
            accessTokenIssuer.Issue(account),
            account.DriverId,
            account.ClientId)
        {
            SecurityStamp = securityStamp,
        };
}
