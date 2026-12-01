using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Tests.Authorization;

public class AccessGuardTests
{
    private static readonly UserId Target = new(7);

    [Fact]
    public void An_anonymous_caller_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        var failure = Assert.Throws<ForbiddenException>(() => guard.RequireSelf(Target));

        Assert.Equal(ErrorCode.AUTH_UNAUTHENTICATED, failure.Code);
    }

    [Fact]
    public void A_different_non_admin_caller_is_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser(new UserId(8), UserRole.Client));

        var failure = Assert.Throws<ForbiddenException>(() => guard.RequireSelf(Target));

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Theory]
    [InlineData(UserRole.Client)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Dispatcher)]
    public void The_caller_reading_their_own_row_passes(UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        guard.RequireSelf(Target);
    }

    [Fact]
    public void An_admin_reading_another_user_passes()
    {
        var guard = new AccessGuard(new StubCurrentUser(new UserId(8), UserRole.Admin));

        guard.RequireSelf(Target);
    }

    [Fact]
    public void An_anonymous_caller_asking_for_a_role_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        var failure = Assert.Throws<ForbiddenException>(() => guard.RequireRole(UserRole.Dispatcher));

        Assert.Equal(ErrorCode.AUTH_UNAUTHENTICATED, failure.Code);
    }

    [Theory]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Client)]
    public void A_caller_holding_the_role_passes(UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        guard.RequireRole(role);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Client)]
    public void An_admin_passes_every_role_check(UserRole required)
    {
        var guard = new AccessGuard(new StubCurrentUser(new UserId(8), UserRole.Admin));

        guard.RequireRole(required);
    }

    [Theory]
    [InlineData(UserRole.Client, UserRole.Dispatcher)]
    [InlineData(UserRole.Driver, UserRole.Dispatcher)]
    [InlineData(UserRole.Dispatcher, UserRole.Admin)]
    [InlineData(UserRole.Client, UserRole.Admin)]
    public void A_caller_holding_another_role_is_forbidden(UserRole held, UserRole required)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, held));

        var failure = Assert.Throws<ForbiddenException>(() => guard.RequireRole(required));

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void Holding_the_row_being_addressed_does_not_satisfy_a_role_check()
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Client));

        guard.RequireSelf(Target);

        Assert.Throws<ForbiddenException>(() => guard.RequireRole(UserRole.Dispatcher));
    }

    [Fact]
    public void Reading_a_caller_that_is_not_there_throws_rather_than_answering_user_zero()
    {
        var anonymous = new StubCurrentUser();

        Assert.Throws<InvalidOperationException>(() => anonymous.UserId);
        Assert.Throws<InvalidOperationException>(() => anonymous.Role);
    }

    [Fact]
    public void An_anonymous_caller_asked_for_a_role_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        var failure = Assert.Throws<ForbiddenException>(() => guard.RequireRole(UserRole.Dispatcher));

        Assert.Equal(ErrorCode.AUTH_UNAUTHENTICATED, failure.Code);
    }

    [Theory]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Client)]
    public void The_caller_holding_the_required_role_passes(UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        guard.RequireRole(role);
    }

    [Theory]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Client)]
    public void No_role_but_admin_satisfies_a_check_for_admin(UserRole role)
    {
        // Guards against an early return for any authenticated caller.
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        var failure = Assert.Throws<ForbiddenException>(() => guard.RequireRole(UserRole.Admin));

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void An_anonymous_caller_asking_for_a_scope_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        var failure = Assert.Throws<ForbiddenException>(() => _ = guard.RequireScope());

        Assert.Equal(ErrorCode.AUTH_UNAUTHENTICATED, failure.Code);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    public void A_caller_who_runs_dispatch_is_unrestricted(UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        var scope = guard.RequireScope();

        Assert.Null(scope.DriverId);
        Assert.Null(scope.ClientId);
    }

    [Fact]
    public void A_driver_is_narrowed_to_their_own_driver_row_and_to_nothing_else()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        var scope = guard.RequireScope();

        Assert.Equal(new DriverId(4), scope.DriverId);

        Assert.Null(scope.ClientId);
    }

    [Fact]
    public void A_client_is_narrowed_to_their_own_client_row_and_to_nothing_else()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        var scope = guard.RequireScope();

        Assert.Equal(new ClientId(9), scope.ClientId);
        Assert.Null(scope.DriverId);
    }

    [Theory]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Client)]
    public void A_caller_whose_row_id_is_missing_is_forbidden_rather_than_widened(UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        var failure = Assert.Throws<ForbiddenException>(() => _ = guard.RequireScope());

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void A_driver_holding_a_client_id_is_still_scoped_by_their_driver_row()
    {
        var guard = new AccessGuard(new StubCurrentUser(
            Target,
            UserRole.Driver,
            driverId: new DriverId(4),
            clientId: new ClientId(9)));

        var scope = guard.RequireScope();

        Assert.Equal(new DriverId(4), scope.DriverId);
        Assert.Null(scope.ClientId);
    }

    [Fact]
    public void An_anonymous_caller_asking_about_an_assignment_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        var failure = Assert.Throws<ForbiddenException>(
            () => guard.RequireAssignedDriver(new DriverId(4)));

        Assert.Equal(ErrorCode.AUTH_UNAUTHENTICATED, failure.Code);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    public void Dispatch_may_advance_any_delivery_including_an_unassigned_one(UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        guard.RequireAssignedDriver(new DriverId(4));
        guard.RequireAssignedDriver(null);
    }

    [Fact]
    public void The_assigned_driver_may_advance_their_own_delivery()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        guard.RequireAssignedDriver(new DriverId(4));
    }

    [Fact]
    public void A_driver_may_not_advance_another_drivers_delivery()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        var failure = Assert.Throws<ForbiddenException>(
            () => guard.RequireAssignedDriver(new DriverId(5)));

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void A_driver_may_not_advance_an_unassigned_delivery()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        var failure = Assert.Throws<ForbiddenException>(() => guard.RequireAssignedDriver(null));

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void A_driver_carrying_no_driver_row_id_is_refused_rather_than_widened()
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Driver));

        var failure = Assert.Throws<ForbiddenException>(
            () => guard.RequireAssignedDriver(new DriverId(4)));

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void A_client_may_never_advance_a_delivery_even_their_own()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        var failure = Assert.Throws<ForbiddenException>(
            () => guard.RequireAssignedDriver(new DriverId(4)));

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void An_anonymous_caller_asking_about_a_conversation_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        var failure = Assert.Throws<ForbiddenException>(
            () => guard.RequireChatParticipant(new DriverId(4)));

        Assert.Equal(ErrorCode.AUTH_UNAUTHENTICATED, failure.Code);

        Assert.Equal(
            ErrorCode.AUTH_UNAUTHENTICATED,
            Assert.Throws<ForbiddenException>(() => guard.RequireChatParticipant(null)).Code);
    }

    [Fact]
    public void A_dispatcher_reaches_the_roster_and_every_conversation()
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Dispatcher));

        guard.RequireChatParticipant(null);
        guard.RequireChatParticipant(new DriverId(4));
        guard.RequireChatParticipant(new DriverId(5));
    }

    [Fact]
    public void A_driver_reaches_their_own_conversation_and_no_other()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        guard.RequireChatParticipant(new DriverId(4));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireChatParticipant(new DriverId(5))).Code);
    }

    [Fact]
    public void A_driver_is_offered_no_roster_of_conversations()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        var failure = Assert.Throws<ForbiddenException>(() => guard.RequireChatParticipant(null));

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void A_driver_carrying_no_driver_row_id_reaches_no_conversation_at_all()
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Driver));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireChatParticipant(new DriverId(4))).Code);
    }

    [Fact]
    public void A_client_is_not_a_participant_in_chat()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireChatParticipant(new DriverId(4))).Code);

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(() => guard.RequireChatParticipant(null)).Code);
    }

    [Fact]
    public void An_admin_is_refused_every_conversation_and_the_roster_as_well()
    {
        // Deliberate: admins are locked out of chat. If this fails because an Admin arm was added
        // to AccessGuard, remove the arm.
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Admin));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireChatParticipant(new DriverId(4))).Code);

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(() => guard.RequireChatParticipant(null)).Code);
    }

    [Fact]
    public void An_anonymous_caller_composing_a_delivery_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        var failure = Assert.Throws<ForbiddenException>(() => _ = guard.RequireDeliveryComposer());

        Assert.Equal(ErrorCode.AUTH_UNAUTHENTICATED, failure.Code);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    public void Dispatch_composes_deliveries_for_somebody_else_and_is_answered_no_client_row(
        UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        Assert.Null(guard.RequireDeliveryComposer());
    }

    [Fact]
    public void A_client_composes_for_their_own_row_and_the_guard_names_it()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        Assert.Equal(new ClientId(9), guard.RequireDeliveryComposer());
    }

    [Fact]
    public void A_client_carrying_no_client_row_id_is_forbidden_rather_than_widened()
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Client));

        var failure = Assert.Throws<ForbiddenException>(() => _ = guard.RequireDeliveryComposer());

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void A_driver_composes_nothing_and_is_refused()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        var failure = Assert.Throws<ForbiddenException>(() => _ = guard.RequireDeliveryComposer());

        Assert.Equal(ErrorCode.AUTH_FORBIDDEN, failure.Code);
    }

    [Fact]
    public void An_anonymous_caller_writing_a_review_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        Assert.Equal(
            ErrorCode.AUTH_UNAUTHENTICATED,
            Assert.Throws<ForbiddenException>(() => _ = guard.RequireReviewAuthor()).Code);

        Assert.Equal(
            ErrorCode.AUTH_UNAUTHENTICATED,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireReviewOwner(new ClientId(9))).Code);
    }

    [Fact]
    public void A_client_writes_reviews_as_their_own_client_row()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        Assert.Equal(new ClientId(9), guard.RequireReviewAuthor());
    }

    [Fact]
    public void A_client_carrying_no_client_row_id_may_not_write_a_review()
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Client));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(() => _ = guard.RequireReviewAuthor()).Code);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    public void Nobody_but_a_client_authors_a_review(UserRole role)
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, role, driverId: new DriverId(4), clientId: new ClientId(9)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(() => _ = guard.RequireReviewAuthor()).Code);
    }

    [Fact]
    public void The_author_of_a_review_may_change_it()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        guard.RequireReviewOwner(new ClientId(9));
    }

    [Fact]
    public void A_client_may_not_change_another_clients_review()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireReviewOwner(new ClientId(10))).Code);
    }

    [Fact]
    public void A_review_that_is_not_there_is_refused_before_anybody_learns_it_is_missing()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(() => guard.RequireReviewOwner(null)).Code);
    }

    [Fact]
    public void An_admin_moderates_any_review_including_one_that_is_not_there()
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Admin));

        guard.RequireReviewOwner(new ClientId(9));
        guard.RequireReviewOwner(null);
    }

    [Theory]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    public void Neither_a_dispatcher_nor_a_driver_moderates_a_review(UserRole role)
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, role, driverId: new DriverId(4), clientId: new ClientId(9)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireReviewOwner(new ClientId(9))).Code);
    }

    [Fact]
    public void An_anonymous_caller_asking_whose_shifts_they_may_see_is_unauthenticated()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        Assert.Equal(
            ErrorCode.AUTH_UNAUTHENTICATED,
            Assert.Throws<ForbiddenException>(() => _ = guard.RequireShiftScope()).Code);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    public void Dispatch_is_unrestricted_by_driver_when_reading_shifts(UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role, driverId: new DriverId(4)));

        Assert.Null(guard.RequireShiftScope());
    }

    [Fact]
    public void A_driver_reading_shifts_is_narrowed_to_their_own_row()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        Assert.Equal(new DriverId(4), guard.RequireShiftScope());
    }

    [Fact]
    public void A_driver_with_no_driver_row_id_is_refused_a_shift_scope_rather_than_widened()
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, UserRole.Driver));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(() => _ = guard.RequireShiftScope()).Code);
    }

    [Fact]
    public void A_client_may_not_read_shifts_at_all()
    {
        // RequireScope would give a client (null, clientId), whose null driver half means every shift.
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Client, clientId: new ClientId(9)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(() => _ = guard.RequireShiftScope()).Code);
    }

    [Fact]
    public void An_anonymous_caller_acting_on_a_shift_is_unauthenticated_not_forbidden()
    {
        var guard = new AccessGuard(new StubCurrentUser());

        Assert.Equal(
            ErrorCode.AUTH_UNAUTHENTICATED,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireShiftOwner(new DriverId(4))).Code);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    public void Dispatch_acts_on_any_drivers_shift_including_one_that_is_not_there(UserRole role)
    {
        var guard = new AccessGuard(new StubCurrentUser(Target, role));

        guard.RequireShiftOwner(new DriverId(4));
        guard.RequireShiftOwner(null);
    }

    [Fact]
    public void A_driver_acts_on_their_own_shift()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        guard.RequireShiftOwner(new DriverId(4));
    }

    [Fact]
    public void A_driver_may_not_act_on_another_drivers_shift()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireShiftOwner(new DriverId(5))).Code);
    }

    [Fact]
    public void A_shift_that_is_not_there_is_refused_before_a_driver_learns_it_is_missing()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(Target, UserRole.Driver, driverId: new DriverId(4)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(() => guard.RequireShiftOwner(null)).Code);
    }

    [Fact]
    public void A_client_may_not_act_on_a_shift()
    {
        var guard = new AccessGuard(
            new StubCurrentUser(
                Target,
                UserRole.Client,
                driverId: new DriverId(4),
                clientId: new ClientId(9)));

        Assert.Equal(
            ErrorCode.AUTH_FORBIDDEN,
            Assert.Throws<ForbiddenException>(
                () => guard.RequireShiftOwner(new DriverId(4))).Code);
    }

    private sealed class StubCurrentUser : ICurrentUser
    {
        private readonly UserId? _userId;
        private readonly UserRole? _role;

        public StubCurrentUser()
        {
        }

        public StubCurrentUser(UserId userId, UserRole role, DriverId? driverId = null, ClientId? clientId = null)
        {
            _userId = userId;
            _role = role;
            DriverId = driverId;
            ClientId = clientId;
        }

        public bool IsAuthenticated => _userId is not null;

        public UserId UserId => _userId ?? throw new InvalidOperationException("Anonymous caller.");

        public UserRole Role => _role ?? throw new InvalidOperationException("Anonymous caller.");

        public DriverId? DriverId { get; }

        public ClientId? ClientId { get; }
    }
}
