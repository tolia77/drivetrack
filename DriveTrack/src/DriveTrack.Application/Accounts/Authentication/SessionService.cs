using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Application.Accounts.Authentication;

public sealed class SessionService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard) : ISessionService
{
    public async Task<bool> IsCurrentAsync(
        UserId userId,
        string? securityStamp,
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var stored = await unitOfWork.Users.FindSecurityStampAsync(userId, cancellationToken);

        // The guard reads only claims, so it passes even when the user's row is gone.
        accessGuard.RequireSelf(userId);

        if (stored is null)
        {
            return false;
        }

        return securityStamp is null || string.Equals(stored, securityStamp, StringComparison.Ordinal);
    }
}
