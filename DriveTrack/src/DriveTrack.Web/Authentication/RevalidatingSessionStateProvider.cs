using DriveTrack.Application.Accounts.Authentication;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace DriveTrack.Web.Authentication;

internal sealed class RevalidatingSessionStateProvider(
    ILoggerFactory loggerFactory,
    IServiceScopeFactory scopeFactory) : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval => SessionValidation.Interval;

    protected override async Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState,
        CancellationToken cancellationToken)
    {
        var principal = authenticationState.User;

        if (principal.Identity?.IsAuthenticated != true)
        {
            return true;
        }

        // The circuit's scope is busy rendering; this one has no HttpContext or circuit, so the principal goes via HubCaller.
        await using var scope = scopeFactory.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<HubCaller>().Principal = principal;

        return await SessionValidation.IsCurrentAsync(
            principal,
            scope.ServiceProvider.GetRequiredService<ISessionService>(),
            cancellationToken);
    }
}
