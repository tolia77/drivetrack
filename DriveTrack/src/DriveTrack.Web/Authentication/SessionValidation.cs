using System.Globalization;
using System.Security.Claims;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Authorization;
using DriveTrack.Domain.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace DriveTrack.Web.Authentication;

// Throttled to once per Interval per cookie: the cookie handler runs on every request, static assets included.
internal static class SessionValidation
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private const string ValidatedAtKey = ".drivetrack.validated-at";

    public static Task OnSigningInAsync(CookieSigningInContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Record(context.Properties, Clock(context.HttpContext).GetUtcNow());

        return Task.CompletedTask;
    }

    public static async Task OnValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Principal is not { } principal)
        {
            return;
        }

        var now = Clock(context.HttpContext).GetUtcNow();

        // A timestamp from the future (clock moved back) counts as due.
        if (LastValidated(context.Properties) is { } last && last <= now && now - last < Interval)
        {
            return;
        }

        var http = context.HttpContext;
        var sessions = http.RequestServices.GetRequiredService<ISessionService>();

        // The guard reads HttpContext.User, which is not set until this event answers, so present the principal
        // for this one call and always restore the previous value.
        var previous = http.User;
        bool current;

        try
        {
            http.User = principal;
            current = await IsCurrentAsync(principal, sessions, http.RequestAborted);
        }
        finally
        {
            http.User = previous;
        }

        if (!current)
        {
            context.RejectPrincipal();
            await http.SignOutAsync(context.Scheme.Name);

            return;
        }

        Record(context.Properties, now);
        context.ShouldRenew = true;
    }

    // A cookie principal without a stamp predates the check and is refused; a bearer principal carries none
    // and is only checked for the account still existing.
    public static async Task<bool> IsCurrentAsync(
        ClaimsPrincipal principal,
        ISessionService sessions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(sessions);

        if (!int.TryParse(
                principal.FindFirstValue(DriveTrackClaimTypes.UserId),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var userId))
        {
            return false;
        }

        var stamp = principal.FindFirstValue(ClaimsFactory.SecurityStampClaimType);
        var issuedAsCookie = string.Equals(
            principal.Identity?.AuthenticationType,
            ClaimsFactory.AuthenticationType,
            StringComparison.Ordinal);

        if (issuedAsCookie && stamp is null)
        {
            return false;
        }

        return await sessions.IsCurrentAsync(new UserId(userId), stamp, cancellationToken);
    }

    private static TimeProvider Clock(HttpContext context) =>
        context.RequestServices.GetRequiredService<TimeProvider>();

    private static void Record(AuthenticationProperties properties, DateTimeOffset at) =>
        properties.Items[ValidatedAtKey] = at.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset? LastValidated(AuthenticationProperties properties) =>
        properties.Items.TryGetValue(ValidatedAtKey, out var value)
        && DateTimeOffset.TryParseExact(
            value,
            "O",
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var at)
            ? at
            : null;
}
