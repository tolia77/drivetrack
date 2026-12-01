using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Accounts.Profile;
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Application.Accounts;

public interface IUserService
{
    Task<AuthenticatedSession> RegisterClientAsync(
        RegisterClientCommand command,
        CancellationToken cancellationToken);

    Task<AuthenticatedSession> SignInAsync(SignInCommand command, CancellationToken cancellationToken);

    Task<UserProfile> GetProfileAsync(UserId userId, CancellationToken cancellationToken);

    Task<UserProfile> UpdateProfileAsync(
        UserId userId,
        UpdateProfileCommand command,
        CancellationToken cancellationToken);

    // Rolls the security stamp: every cookie session (the caller's included) is refused at its
    // next revalidation. A bearer token carries no stamp and runs to its own expiry.
    Task ChangePasswordAsync(
        UserId userId,
        ChangePasswordCommand command,
        CancellationToken cancellationToken);

    Task<UserProfile> ChangeEmailAsync(
        UserId userId,
        ChangeEmailCommand command,
        CancellationToken cancellationToken);
}
