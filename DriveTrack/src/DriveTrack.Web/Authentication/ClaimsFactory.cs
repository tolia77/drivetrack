using System.Security.Claims;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Authorization;

namespace DriveTrack.Web.Authentication;

internal static class ClaimsFactory
{
    // Must be non-empty, or ClaimsIdentity.IsAuthenticated is false.
    public const string AuthenticationType = "DriveTrack";

    // Cookie-only (the bearer token does not carry it); SessionValidation compares it with the stored stamp.
    public const string SecurityStampClaimType = "drivetrack/security-stamp";

    public static ClaimsPrincipal Build(AuthenticatedSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var claims = SessionClaims.For(session).Select(claim => new Claim(claim.Type, claim.Value)).ToList();

        if (session.SecurityStamp is { } stamp)
        {
            claims.Add(new Claim(SecurityStampClaimType, stamp));
        }

        // Explicit name/role claim types, so Identity.Name and role checks read our claims, not the WS-Fed defaults.
        var identity = new ClaimsIdentity(
            claims,
            AuthenticationType,
            DriveTrackClaimTypes.Name,
            DriveTrackClaimTypes.Role);

        return new ClaimsPrincipal(identity);
    }
}
