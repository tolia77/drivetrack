
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Web.Components.Routing;

internal static class LandingRoute
{
    public static string For(UserRole role) => role switch
    {
        UserRole.Admin => "/dashboard",
        UserRole.Dispatcher => "/dashboard",
        UserRole.Driver => "/profile",
        UserRole.Client => "/profile",

        _ => throw new ArgumentOutOfRangeException(
            nameof(role),
            role,
            "No landing route is mapped for this role."),
    };
}
