using System.Globalization;
using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Accounts.Profile;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

internal static class ShellCaller
{
    // A null culture is uk-UA.
    public static Task<string> RenderAsync<TComponent>(
        UserRole? role,
        CultureInfo? culture = null,
        string? path = null,
        bool profileFails = false)
        where TComponent : IComponent =>
        ComponentRenderer.RenderAsync<TComponent>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCurrentUser(role));
                services.AddSingleton<IUserService>(new StubUsers(role, profileFails));
                services.AddSingleton<NavigationManager>(new StubNavigationManager(path));
                services.AddSingleton<AntiforgeryStateProvider, StubAntiforgeryStateProvider>();
            },
            culture);

    // Proves the shell follows a navigation via LocationChanged, not just that it reads its path.
    public static Task<string> RenderAfterNavigatingAsync<TComponent>(
        UserRole? role,
        string from,
        string to)
        where TComponent : IComponent
    {
        var navigation = new StubNavigationManager(from);

        return ComponentRenderer.RenderThenAsync<TComponent>(
            services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCurrentUser(role));
                services.AddSingleton<IUserService>(new StubUsers(role, profileFails: false));
                services.AddSingleton<NavigationManager>(navigation);
                services.AddSingleton<AntiforgeryStateProvider, StubAntiforgeryStateProvider>();
            },
            _ =>
            {
                navigation.Go(to);

                return Task.CompletedTask;
            });
    }

    private sealed class StubCurrentUser(UserRole? role) : ICurrentUser
    {
        public bool IsAuthenticated => role is not null;

        public UserId UserId => role is null
            ? throw new InvalidOperationException("There is no authenticated caller.")
            : new UserId(1);

        public UserRole Role => role
            ?? throw new InvalidOperationException("There is no authenticated caller.");

        public DriverId? DriverId => null;

        public ClientId? ClientId => null;
    }

    private sealed class StubUsers(UserRole? role, bool profileFails) : IUserService
    {
        public Task<UserProfile> GetProfileAsync(UserId userId, CancellationToken cancellationToken) =>
            profileFails
                ? Task.FromException<UserProfile>(new NotFoundException(ErrorCode.COMMON_NOT_FOUND, "missing"))
                : Task.FromResult(new UserProfile(
                userId,
                "Ірина",
                "Бондар",
                "iryna@drivetrack.test",
                role ?? throw new InvalidOperationException("There is no authenticated caller."),
                null,
                null));

        public Task<AuthenticatedSession> RegisterClientAsync(
            RegisterClientCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered menu does not open an account.");

        public Task<AuthenticatedSession> SignInAsync(
            SignInCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered menu does not sign anybody in.");

        public Task<UserProfile> UpdateProfileAsync(
            UserId userId,
            UpdateProfileCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered menu must not write.");

        public Task ChangePasswordAsync(
            UserId userId,
            ChangePasswordCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered menu must not write.");

        public Task<UserProfile> ChangeEmailAsync(
            UserId userId,
            ChangeEmailCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered menu must not write.");
    }

    private sealed class StubNavigationManager : NavigationManager
    {
        public StubNavigationManager(string? path) =>
            Initialize("http://localhost/", "http://localhost/" + (path ?? string.Empty).TrimStart('/'));

        public void Go(string path)
        {
            Uri = "http://localhost/" + path.TrimStart('/');

            NotifyLocationChanged(isInterceptedLink: false);
        }
    }

    private sealed class StubAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken? GetAntiforgeryToken() => null;
    }
}
