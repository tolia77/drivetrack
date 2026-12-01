using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Authorization;

/// <summary>Builds identical claims for the cookie and bearer schemes.</summary>
public static class SessionClaims
{
    public static IReadOnlyList<SessionClaim> For(UserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        return Build(
            account.Id,
            account.Role,
            account.DisplayName,
            account.Email,
            account.DriverId,
            account.ClientId);
    }

    public static IReadOnlyList<SessionClaim> For(AuthenticatedSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return Build(
            session.UserId,
            session.Role,
            PersonNames.Display(session.FirstName, session.LastName),
            session.Email,
            session.DriverId,
            session.ClientId);
    }

    private static List<SessionClaim> Build(
        UserId userId,
        UserRole role,
        string displayName,
        string email,
        DriverId? driverId,
        ClientId? clientId)
    {
        var claims = new List<SessionClaim>
        {
            new(DriveTrackClaimTypes.UserId, userId.Value.ToString(CultureInfo.InvariantCulture)),
            new(DriveTrackClaimTypes.Role, role.ToString()),
            new(DriveTrackClaimTypes.Name, displayName),
            new(DriveTrackClaimTypes.Email, email),
        };

        // Omit absent ids rather than issuing empty claims.
        if (driverId is { } driver)
        {
            claims.Add(new(DriveTrackClaimTypes.DriverId, driver.Value.ToString(CultureInfo.InvariantCulture)));
        }

        if (clientId is { } client)
        {
            claims.Add(new(DriveTrackClaimTypes.ClientId, client.Value.ToString(CultureInfo.InvariantCulture)));
        }

        return claims;
    }
}
