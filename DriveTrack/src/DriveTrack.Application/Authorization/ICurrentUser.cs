
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Authorization;

public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>
    /// Throws for an anonymous caller rather than returning default, so user zero can never match a
    /// real row.
    /// </summary>
    UserId UserId { get; }

    UserRole Role { get; }

    DriverId? DriverId { get; }

    ClientId? ClientId { get; }
}
