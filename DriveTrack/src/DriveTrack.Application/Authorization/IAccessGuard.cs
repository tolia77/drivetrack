
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Authorization;

/// <summary>
/// The single place authorization is decided. Every public Application service method calls it
/// unless listed in <see cref="PublicEntryPoints"/>; GuardCoverageTests enforces this. Members
/// throw rather than return bool so a forgotten <c>if</c> cannot pass. Admin passes every check
/// except <see cref="RequireChatParticipant"/> and <see cref="RequireReviewAuthor"/>, deliberately.
/// </summary>
public interface IAccessGuard
{
    void RequireSelf(UserId userId);

    /// <summary>Admin also passes, so <c>RequireRole(Dispatcher)</c> means "dispatcher or admin".</summary>
    void RequireRole(UserRole role);

    /// <summary>Both ids null means unrestricted.</summary>
    AccessScope RequireScope();

    /// <summary>
    /// Null (unassigned or missing delivery) matches no driver, so callers may check this before
    /// answering 404 without revealing whether the row exists.
    /// </summary>
    void RequireAssignedDriver(DriverId? assignedDriverId);

    /// <summary>Returns the client row composed for, or null when dispatch composes for someone else.</summary>
    ClientId? RequireDeliveryComposer();

    /// <summary>A null thread asks about the roster, which only dispatchers have.</summary>
    void RequireChatParticipant(DriverId? thread);

    ClientId RequireReviewAuthor();

    /// <summary>Null (missing review) never matches, so this may be checked before answering 404.</summary>
    void RequireReviewOwner(ClientId? ownerId);

    /// <summary>
    /// Separate from <see cref="RequireScope"/> on purpose: a client's scope has a null driver half,
    /// which a shift query would read as "every shift".
    /// </summary>
    DriverId? RequireShiftScope();

    /// <summary>Null (missing shift) never matches, so this may be checked before answering 404.</summary>
    void RequireShiftOwner(DriverId? ownerDriverId);
}
