using System.Security.Claims;

namespace DriveTrack.Web.Authentication;

// Scoped: SignalR creates a scope per hub invocation, so one holder serves one caller.
// Public because ChatHub takes it as a constructor parameter.
public sealed class HubCaller
{
    public ClaimsPrincipal? Principal { get; set; }
}
