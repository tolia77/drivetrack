using System.Globalization;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Chat;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Drivers;
using DriveTrack.Web.Authentication;
using DriveTrack.Web.Components.Failures;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace DriveTrack.Web.Hubs;

// Both schemes are named: browsers use the cookie, the integration suite uses a bearer token. The
// bearer handler is challenged last so an unauthenticated programmatic caller gets 401, not a redirect.
[Authorize(AuthenticationSchemes = AuthenticationSchemes.Cookie + "," + JwtBearerDefaults.AuthenticationScheme)]
public sealed class ChatHub(IChatService chat, ISessionService sessions, HubCaller caller) : Hub
{
    public const string ReceiveMessageMethod = "ReceiveMessage";

    public static string GroupFor(DriverId driverId) =>
        "driver-" + driverId.Value.ToString(CultureInfo.InvariantCulture);

    public async Task<IReadOnlyList<ChatThreadSummary>> ListThreads()
    {
        Adopt();
        await RequireCurrentSessionAsync();

        try
        {
            return await chat.ListThreadsAsync(Context.ConnectionAborted);
        }
        catch (DriveTrackException failure)
        {
            throw Translate(failure);
        }
    }

    public async Task<ChatThread> JoinThread(int driverId)
    {
        Adopt();
        await RequireCurrentSessionAsync();

        var thread = new DriverId(driverId);

        ChatThread history;

        try
        {
            // Before the group join: a connection added first would keep receiving a conversation it
            // was refused.
            history = await chat.GetThreadAsync(thread, Context.ConnectionAborted);
        }
        catch (DriveTrackException failure)
        {
            throw Translate(failure);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(thread), Context.ConnectionAborted);

        return history;
    }

    public Task LeaveThread(int driverId)
    {
        Adopt();

        return Groups.RemoveFromGroupAsync(
            Context.ConnectionId,
            GroupFor(new DriverId(driverId)),
            Context.ConnectionAborted);
    }

    // text is nullable so an empty draft reaches the validator rather than failing in the hub binder.
    public async Task Send(int driverId, string? text)
    {
        Adopt();
        await RequireCurrentSessionAsync();

        var thread = new DriverId(driverId);

        ChatMessage stored;

        try
        {
            stored = await chat.SendAsync(
                new SendMessageCommand(thread, text),
                Context.ConnectionAborted);
        }
        catch (DriveTrackException failure)
        {
            throw Translate(failure);
        }

        // Broadcast the stored row, not the typed text. No cancellation token: a sender dropping
        // between commit and broadcast must not cancel delivery to everyone else.
        await Clients.Group(GroupFor(thread)).SendAsync(ReceiveMessageMethod, driverId, stored);
    }

    // SignalR gives each invocation its own scope, so this is safe to call first in every method.
    private void Adopt() => caller.Principal = Context.User;

    // A connection keeps its handshake principal, so cookie revalidation never sees it again; each
    // call re-checks the session instead.
    private async Task RequireCurrentSessionAsync()
    {
        var principal = Context.User ?? new System.Security.Claims.ClaimsPrincipal();

        if (await SessionValidation.IsCurrentAsync(principal, sessions, Context.ConnectionAborted))
        {
            return;
        }

        Context.Abort();

        throw Translate(new ForbiddenException(
            ErrorCode.AUTH_UNAUTHENTICATED,
            "The hub connection's session no longer belongs to its account."));
    }

    // Only a resource key crosses the wire: a HubException message reaches the browser verbatim.
    private static HubException Translate(DriveTrackException failure) =>
        new(FailureKeys.For(failure)[0].MessageKey);
}
