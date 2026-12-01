using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Authorization;

/// <summary>
/// Anonymous callers get 401, not 403: the session-expiry flow branches on that code. The admin
/// override lives only here, and any role without an arm (including a new one) is refused.
/// </summary>
public sealed class AccessGuard(ICurrentUser currentUser) : IAccessGuard
{
    public void RequireSelf(UserId userId)
    {
        RequireAuthenticated("attempted an operation reserved to user " + userId);

        if (currentUser.Role == UserRole.Admin || currentUser.UserId == userId)
        {
            return;
        }

        throw Forbidden(Caller + " attempted an operation reserved to user " + userId + ".");
    }

    public void RequireRole(UserRole role)
    {
        RequireAuthenticated("attempted an operation reserved to role " + role);

        if (currentUser.Role == UserRole.Admin || currentUser.Role == role)
        {
            return;
        }

        throw Forbidden(
            Caller + " holds role " + currentUser.Role
                + " and attempted an operation reserved to role " + role + ".");
    }

    public AccessScope RequireScope()
    {
        RequireAuthenticated("asked for the rows they are allowed to see");

        if (IsDispatchOrAdmin)
        {
            return new AccessScope(null, null);
        }

        // A missing row-id claim is refused, never widened to unrestricted.
        if (currentUser.Role == UserRole.Driver)
        {
            return currentUser.DriverId is { } driverId
                ? new AccessScope(driverId, null)
                : throw Undeterminable("driver", "rows they may see");
        }

        if (currentUser.Role == UserRole.Client)
        {
            return currentUser.ClientId is { } clientId
                ? new AccessScope(null, clientId)
                : throw Undeterminable("client", "rows they may see");
        }

        throw Forbidden("No row scope is defined for role " + currentUser.Role + ".");
    }

    public void RequireAssignedDriver(DriverId? assignedDriverId) =>
        RequireOwningDriverOrDispatch(
            assignedDriverId,
            "attempted to act on a delivery's lifecycle",
            "is not the driver this delivery is assigned to",
            "has no part in a delivery's status lifecycle");

    public ClientId? RequireDeliveryComposer()
    {
        RequireAuthenticated("attempted to compose a delivery");

        // Null: dispatch composes on behalf of a client named in the command.
        if (IsDispatchOrAdmin)
        {
            return null;
        }

        if (currentUser.Role == UserRole.Client)
        {
            return currentUser.ClientId is { } clientId
                ? clientId
                : throw Undeterminable("client", "row a request would be attached to");
        }

        throw RoleRefused("does not compose deliveries");
    }

    public void RequireChatParticipant(DriverId? thread)
    {
        RequireAuthenticated("attempted to reach a driver's conversation");

        if (currentUser.Role == UserRole.Dispatcher)
        {
            return;
        }

        if (currentUser.Role == UserRole.Driver)
        {
            // A null thread is the roster, which a driver is not offered.
            if (IsOwnDriver(thread))
            {
                return;
            }

            throw Forbidden(Caller + " holds role Driver and is not a participant in that conversation.");
        }

        // Deliberately no admin override: admins moderate rather than dispatch.
        throw RoleRefused("is not a participant in chat");
    }

    public ClientId RequireReviewAuthor()
    {
        RequireAuthenticated("attempted to write or read reviews of their own");

        if (currentUser.Role == UserRole.Client)
        {
            return currentUser.ClientId is { } clientId
                ? clientId
                : throw Undeterminable("client", "row a review would be attached to");
        }

        // Deliberately no admin override: an admin authoring feedback would be manufacturing it.
        throw RoleRefused("does not author reviews");
    }

    public void RequireReviewOwner(ClientId? ownerId)
    {
        RequireAuthenticated("attempted to change a review");

        if (currentUser.Role == UserRole.Admin)
        {
            return;
        }

        if (currentUser.Role == UserRole.Client)
        {
            // A missing review arrives as null and never matches, so its existence is not revealed.
            if (ownerId is { } owner && currentUser.ClientId == owner)
            {
                return;
            }

            throw Forbidden(Caller + " holds role Client and did not write that review.");
        }

        throw RoleRefused("does not moderate reviews");
    }

    public DriverId? RequireShiftScope()
    {
        RequireAuthenticated("asked whose shifts they are allowed to see");

        if (IsDispatchOrAdmin)
        {
            return null;
        }

        if (currentUser.Role == UserRole.Driver)
        {
            return currentUser.DriverId is { } driverId
                ? driverId
                : throw Undeterminable("driver", "shifts they may see");
        }

        // A client must be refused here: a null driver id would read as "every shift".
        throw RoleRefused("has no part in driver shifts");
    }

    public void RequireShiftOwner(DriverId? ownerDriverId) =>
        RequireOwningDriverOrDispatch(
            ownerDriverId,
            "attempted to act on a driver's shift",
            "is not the driver that shift belongs to",
            "has no part in driver shifts");

    private string Caller => "User " + currentUser.UserId;

    private bool IsDispatchOrAdmin => currentUser.Role is UserRole.Admin or UserRole.Dispatcher;

    // A null subject (unassigned or missing row) never matches, so existence is not revealed.
    private bool IsOwnDriver(DriverId? subject) =>
        subject is { } requested && currentUser.DriverId == requested;

    private void RequireOwningDriverOrDispatch(
        DriverId? subject,
        string attempted,
        string notTheirs,
        string noPart)
    {
        RequireAuthenticated(attempted);

        if (IsDispatchOrAdmin)
        {
            return;
        }

        if (currentUser.Role == UserRole.Driver)
        {
            if (IsOwnDriver(subject))
            {
                return;
            }

            throw Forbidden(Caller + " holds role Driver and " + notTheirs + ".");
        }

        throw RoleRefused(noPart);
    }

    private void RequireAuthenticated(string attempted)
    {
        if (!currentUser.IsAuthenticated)
        {
            throw new ForbiddenException(
                ErrorCode.AUTH_UNAUTHENTICATED,
                "An anonymous caller " + attempted + ".");
        }
    }

    private static ForbiddenException Forbidden(string reason) => new(ErrorCode.AUTH_FORBIDDEN, reason);

    private ForbiddenException RoleRefused(string rule) =>
        Forbidden("Role " + currentUser.Role + " " + rule + ".");

    private ForbiddenException Undeterminable(string rowKind, string subject) =>
        Forbidden(
            Caller + " holds role " + currentUser.Role + " and carries no " + rowKind
                + " row id, so the " + subject + " cannot be determined.");
}
