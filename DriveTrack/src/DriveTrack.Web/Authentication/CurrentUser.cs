using System.Globalization;
using System.Security.Claims;
using DriveTrack.Application.Authorization;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using Microsoft.AspNetCore.Components.Authorization;

namespace DriveTrack.Web.Authentication;

internal sealed class CurrentUser(
    IHttpContextAccessor httpContextAccessor,
    IServiceProvider services) : ICurrentUser
{
    public bool IsAuthenticated => AuthenticatedPrincipal is not null;

    public UserId UserId => new(RequireInt(DriveTrackClaimTypes.UserId));

    public UserRole Role
    {
        get
        {
            var value = Require().FindFirstValue(DriveTrackClaimTypes.Role);

            if (value is null || !Enum.TryParse<UserRole>(value, ignoreCase: false, out var role))
            {
                throw new InvalidOperationException(
                    "The authenticated caller carries no recognised role claim.");
            }

            return role;
        }
    }

    public DriverId? DriverId =>
        AuthenticatedPrincipal is { } principal
        && ReadInt(principal, DriveTrackClaimTypes.DriverId) is { } value
            ? new DriverId(value)
            : null;

    public ClientId? ClientId =>
        AuthenticatedPrincipal is { } principal
        && ReadInt(principal, DriveTrackClaimTypes.ClientId) is { } value
            ? new ClientId(value)
            : null;

    // Sources are tried in order and one that cannot answer falls through, so an ambient anonymous
    // HttpContext never shadows the hub or circuit caller actually being served.
    private ClaimsPrincipal? AuthenticatedPrincipal =>
        Authenticated(httpContextAccessor.HttpContext?.User)
        ?? Authenticated(HubPrincipal())
        ?? Authenticated(CircuitPrincipal());

    private static ClaimsPrincipal? Authenticated(ClaimsPrincipal? principal) =>
        principal is { Identity.IsAuthenticated: true }
        && ReadInt(principal, DriveTrackClaimTypes.UserId) is not null
            ? principal
            : null;

    private ClaimsPrincipal? HubPrincipal() => services.GetService<HubCaller>()?.Principal;

    // An incomplete auth-state task is treated as anonymous rather than awaited: blocking a render deadlocks the circuit.
    private ClaimsPrincipal? CircuitPrincipal()
    {
        var provider = services.GetService<AuthenticationStateProvider>();

        if (provider is null)
        {
            return null;
        }

        try
        {
            var state = provider.GetAuthenticationStateAsync();

            return state.IsCompletedSuccessfully ? state.Result.User : null;
        }
        catch (InvalidOperationException)
        {
            // Thrown outside a Razor component's scope, i.e. in every hub scope: no caller here.
            return null;
        }
    }

    private ClaimsPrincipal Require() =>
        AuthenticatedPrincipal
        ?? throw new InvalidOperationException(
                "There is no authenticated caller. Check ICurrentUser.IsAuthenticated, or let "
                    + "IAccessGuard answer - reading a caller that is not there would otherwise "
                    + "yield user zero and compare equal to nothing.");

    private int RequireInt(string claimType) =>
        ReadInt(Require(), claimType)
        ?? throw new InvalidOperationException(
            "The authenticated caller carries no '" + claimType + "' claim.");

    private static int? ReadInt(ClaimsPrincipal principal, string claimType)
    {
        var value = principal.FindFirstValue(claimType);

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }
}
