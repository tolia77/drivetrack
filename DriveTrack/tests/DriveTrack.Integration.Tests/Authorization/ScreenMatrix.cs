using System.Reflection;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Architecture;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

using Guard = DriveTrack.Application.Authorization.IAccessGuard;

namespace DriveTrack.Integration.Tests.Authorization;

internal enum ScreenRefusal
{
    /// <summary>Must not refuse anyone, or a refusal becomes a redirect loop.</summary>
    None,

    Router,

    /// <summary>Bare [Authorize] on purpose; the refusal is asserted via EndpointMatrix and HubBoundaryTests.</summary>
    Service,
}

internal static class ScreenMatrix
{
    public static readonly string[] AnonymousRoutes =
        ["/", "/Error", "/access-denied", "/not-found", "/register", "/sign-in"];

    public static readonly IReadOnlyList<ScreenRow> Rows =
    [
        Open("/"),
        Open("/sign-in"),
        Open("/register"),
        Open("/access-denied"),
        Open("/not-found"),
        Open("/Error"),

        Router("/dashboard", UserRole.Dispatcher, UserRole.Admin),
        Router("/deliveries", UserRole.Dispatcher, UserRole.Admin),

        // A template cannot be requested; the probe is a concrete id. It need not exist: the router decides
        // before the page reads anything, and an unknown id is the page's own banner, still a 200.
        Router("/deliveries/{Id:int}", UserRole.Dispatcher, UserRole.Admin) with { Probe = "/deliveries/1" },
        Router("/deliveries/new", UserRole.Dispatcher, UserRole.Admin),
        Router("/deliveries/{Id:int}/edit", UserRole.Dispatcher, UserRole.Admin) with { Probe = "/deliveries/1/edit" },
        Router("/drivers", UserRole.Dispatcher, UserRole.Admin),
        Router("/vehicles", UserRole.Dispatcher, UserRole.Admin),
        Router("/shifts", UserRole.Dispatcher, UserRole.Admin),
        Router("/my-shifts", UserRole.Driver),
        Router("/my-deliveries", UserRole.Driver, UserRole.Client),

        Service("/profile", "UserService.GetProfileAsync", nameof(Guard.RequireSelf)),
        Service("/chat", "ChatService.ListThreadsAsync", nameof(Guard.RequireChatParticipant)),
        Service("/reviews", "ReviewService.ListAsync", nameof(Guard.RequireRole)),
        Service("/clients", "ClientAdministrationService.ListAsync", nameof(Guard.RequireRole)),
        Service("/dispatchers", "DispatcherAdministrationService.ListAsync", nameof(Guard.RequireRole)),
        Service("/notifications", "NotificationLogService.ListAsync", nameof(Guard.RequireRole)),
    ];

    public static IReadOnlyList<string> ReflectedRoutes() =>
    [
        .. LayerAssemblies.Resolve("DriveTrack.Web")
            .GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Where(type => typeof(IComponent).IsAssignableFrom(type))
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>())
            .Select(route => route.Template)
            .Order(StringComparer.Ordinal),
    ];

    public static Type ComponentFor(string route) =>
        LayerAssemblies.Resolve("DriveTrack.Web")
            .GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Where(type => typeof(IComponent).IsAssignableFrom(type))
            .Single(type => type.GetCustomAttributes<RouteAttribute>()
                .Any(attribute => string.Equals(attribute.Template, route, StringComparison.Ordinal)));

    public static IReadOnlyList<UserRole> DeclaredRoles(Type component) =>
    [
        .. component
            .GetCustomAttributes<AuthorizeAttribute>()
            .Select(attribute => attribute.Roles)
            .Where(roles => !string.IsNullOrWhiteSpace(roles))
            .SelectMany(roles => roles!.Split(','))
            .Select(role => Enum.Parse<UserRole>(role.Trim())),
    ];

    private static ScreenRow Open(string route) =>
        new(route, ScreenRefusal.None, [.. EndpointMatrix.Roles], Service: null, Guard: null);

    private static ScreenRow Router(string route, params UserRole[] allowed) =>
        new(route, ScreenRefusal.Router, allowed, Service: null, Guard: null);

    private static ScreenRow Service(string route, string service, string guard) =>
        new(route, ScreenRefusal.Service, [.. EndpointMatrix.Roles], service, guard);
}

internal sealed record ScreenRow(
    string Route,
    ScreenRefusal Refusal,
    IReadOnlyList<UserRole> Allowed,
    string? Service,
    string? Guard)
{
    // The address actually requested; a parameterised route names a concrete one.
    public string? Probe { get; init; }

    public string Path => Probe ?? Route;
}
