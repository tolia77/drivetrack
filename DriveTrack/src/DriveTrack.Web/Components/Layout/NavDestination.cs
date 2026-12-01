
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Web.Components.Layout;

public enum NavDestination
{
    Dashboard,

    Profile,

    Drivers,

    Vehicles,

    Clients,

    Dispatchers,

    Deliveries,

    MyDeliveries,

    Notifications,

    Chat,

    Reviews,

    Shifts,

    MyShifts,
}

// What each role is offered. Hiding a link is a convenience only: IAccessGuard is the authorization.
// No link is offered that the guard would always refuse.
internal static class NavDestinations
{
    private static readonly IReadOnlySet<NavDestination> Personal =
        new HashSet<NavDestination> { NavDestination.Profile };

    private static readonly IReadOnlySet<NavDestination> Assigned =
        new HashSet<NavDestination>(Personal) { NavDestination.MyDeliveries };

    private static readonly IReadOnlySet<NavDestination> Driver =
        new HashSet<NavDestination>(Assigned)
        {
            NavDestination.Chat,
            NavDestination.MyShifts,
        };

    // Drivers are not offered reviews: they are the party being judged.
    private static readonly IReadOnlySet<NavDestination> Client =
        new HashSet<NavDestination>(Assigned) { NavDestination.Reviews };

    private static readonly IReadOnlySet<NavDestination> Fleet = new HashSet<NavDestination>(Personal)
    {
        NavDestination.Drivers,
        NavDestination.Vehicles,
        NavDestination.Deliveries,
        NavDestination.Shifts,
    };

    private static readonly IReadOnlySet<NavDestination> Dispatch =
        new HashSet<NavDestination>(Fleet)
        {
            NavDestination.Clients,
            NavDestination.Reviews,
            NavDestination.Dashboard,
        };

    private static readonly IReadOnlySet<NavDestination> Dispatcher =
        new HashSet<NavDestination>(Dispatch) { NavDestination.Chat };

    // Built from Dispatch, not Dispatcher: admins are deliberately refused chat.
    private static readonly IReadOnlySet<NavDestination> Administrator =
        new HashSet<NavDestination>(Dispatch)
        {
            NavDestination.Dispatchers,
            NavDestination.Notifications,
        };

    public static IReadOnlySet<NavDestination> Anonymous { get; } =
        new HashSet<NavDestination>();

    public static IReadOnlySet<NavDestination> For(UserRole role) => role switch
    {
        UserRole.Admin => Administrator,
        UserRole.Dispatcher => Dispatcher,
        UserRole.Driver => Driver,
        UserRole.Client => Client,
        _ => throw new ArgumentOutOfRangeException(
            nameof(role),
            role,
            "No navigation destinations are mapped for this role."),
    };
}
