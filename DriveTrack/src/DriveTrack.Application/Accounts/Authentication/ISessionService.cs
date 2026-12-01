
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Application.Accounts.Authentication;

public interface ISessionService
{
    /// <summary>A null stamp checks existence only; it is for bearer tokens, which carry no stamp.</summary>
    Task<bool> IsCurrentAsync(UserId userId, string? securityStamp, CancellationToken cancellationToken);
}
