using System.Net;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Shifts;
using DriveTrack.Infrastructure.Persistence;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Integration.Tests.Shifts;

public class ShiftManagementTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_driver_goes_on_duty_and_off_duty_against_one_row_stamped_by_the_clock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Truncated to the microsecond, which is what timestamptz stores.
        var now = DateTimeOffset.UtcNow;
        var clock = new FixedTimeProvider(new DateTimeOffset(now.Ticks - (now.Ticks % 10), TimeSpan.Zero));

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, clock: clock);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var started = clock.Now;

        using (var response = await ShiftApi.StartAsync(
                   client, driver.Token, driver.DriverId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var shift = await FleetApi.DataAsync(response, cancellationToken);

            Assert.Equal(driver.DriverId, shift.GetProperty("driverId").GetInt32());
            Assert.Equal(started, shift.GetProperty("startedAt").GetDateTimeOffset());
            Assert.Equal(JsonValueKind.Null, shift.GetProperty("endedAt").ValueKind);
            Assert.True(shift.GetProperty("isOpen").GetBoolean());
        }

        clock.Now = started.AddHours(8);

        using (var response = await ShiftApi.EndAsync(
                   client, driver.Token, driver.DriverId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var shift = await FleetApi.DataAsync(response, cancellationToken);

            Assert.Equal(started, shift.GetProperty("startedAt").GetDateTimeOffset());
            Assert.Equal(clock.Now, shift.GetProperty("endedAt").GetDateTimeOffset());
            Assert.False(shift.GetProperty("isOpen").GetBoolean());
        }

        var rows = await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Single(rows);

        Assert.False(string.IsNullOrWhiteSpace(rows[0].GetProperty("driverName").GetString()));
    }

    [Fact]
    public async Task A_driver_who_is_already_on_duty_cannot_start_a_second_shift()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await ShiftApi.StartedAsync(client, driver.Token, driver.DriverId, cancellationToken);

        using (var second = await ShiftApi.StartAsync(
                   client, driver.Token, driver.DriverId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                second, HttpStatusCode.Conflict, ErrorCode.SHIFT_ALREADY_OPEN, cancellationToken);
        }

        Assert.Single(await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken));
    }

    [Fact]
    public async Task Two_starts_racing_for_one_driver_leave_exactly_one_row_and_one_409()
    {
        // Both requests are in flight before either commits, so only the partial unique index keeps it to one
        // row. The loser gets the lookup's 409 or the index's, depending on timing.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var first = ShiftApi.StartAsync(client, driver.Token, driver.DriverId, cancellationToken);
        var second = ShiftApi.StartAsync(client, driver.Token, driver.DriverId, cancellationToken);

        var responses = await Task.WhenAll(first, second);

        try
        {
            var statuses = responses.Select(response => response.StatusCode).Order().ToArray();

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], statuses);

            var loser = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);

            // Either code is acceptable; a third answer (an untranslated 500, say) must fail.
            var code = (await FleetApi.ReadAsync(loser, cancellationToken))
                .GetProperty("error")
                .GetProperty("code")
                .GetString();

            Assert.Contains(
                code,
                new[]
                {
                    nameof(ErrorCode.SHIFT_ALREADY_OPEN),
                    nameof(ErrorCode.PERSISTENCE_UNIQUE_VIOLATION),
                });

            await FleetApi.AssertFailureAsync(
                loser,
                HttpStatusCode.Conflict,
                Enum.Parse<ErrorCode>(code!),
                cancellationToken);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        // Exactly one row, which is the half the status codes cannot prove.
        Assert.Single(await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken));
    }

    [Fact]
    public async Task Ending_a_shift_that_was_never_started_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        using var response = await ShiftApi.EndAsync(
            client, driver.Token, driver.DriverId, cancellationToken);

        await FleetApi.AssertFailureAsync(
            response, HttpStatusCode.Conflict, ErrorCode.SHIFT_NOT_OPEN, cancellationToken);
    }

    [Fact]
    public async Task A_shift_recorded_with_a_backwards_window_is_refused_naming_the_end()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var start = DateTimeOffset.UnixEpoch.AddYears(56);

        using (var response = await ShiftApi.CreateAsync(
                   client, dispatcher, driver.DriverId, start, start.AddHours(-1), cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.UnprocessableContent,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);

            var envelope = await FleetApi.ReadAsync(response, cancellationToken);
            var fields = envelope.GetProperty("error").GetProperty("fields");

            Assert.Equal(
                ["endedAt"],
                fields.EnumerateObject().Select(field => field.Name).ToArray());
        }

        Assert.Empty(await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken));
    }

    [Fact]
    public async Task An_edit_that_moves_only_the_start_is_judged_on_the_window_it_would_produce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var start = DateTimeOffset.UnixEpoch.AddYears(56);

        var shiftId = await ShiftApi.RecordedAsync(
            client, dispatcher, driver.DriverId, start, start.AddHours(8), cancellationToken);

        using (var response = await ShiftApi.EditAsync(
                   client, dispatcher, shiftId, cancellationToken, startedAt: start.AddHours(9)))
        {
            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.UnprocessableContent,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);

            var fields = (await FleetApi.ReadAsync(response, cancellationToken))
                .GetProperty("error")
                .GetProperty("fields");

            Assert.Equal(
                ["endedAt", "startedAt"],
                fields.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal).ToArray());
        }

        using var accepted = await ShiftApi.EditAsync(
            client, dispatcher, shiftId, cancellationToken, startedAt: start.AddMinutes(10));

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        var edited = await FleetApi.DataAsync(accepted, cancellationToken);

        Assert.Equal(start.AddMinutes(10), edited.GetProperty("startedAt").GetDateTimeOffset());

        Assert.Equal(start.AddHours(8), edited.GetProperty("endedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_closed_shift_cannot_be_reopened_because_the_payload_cannot_say_so()
    {
        // Optional<DateTimeOffset> has no present-null case, so the converter refuses the payload.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var start = DateTimeOffset.UnixEpoch.AddYears(56);

        var shiftId = await ShiftApi.RecordedAsync(
            client, dispatcher, driver.DriverId, start, start.AddHours(8), cancellationToken);

        using (var response = await ShiftApi.EditAsync(
                   client, dispatcher, shiftId, cancellationToken, sendNullEnd: true))
        {
            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.UnprocessableContent,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }

        using var read = await ShiftApi.GetAsync(client, dispatcher, shiftId, cancellationToken);

        var shift = await FleetApi.DataAsync(read, cancellationToken);

        Assert.Equal(start.AddHours(8), shift.GetProperty("endedAt").GetDateTimeOffset());
        Assert.False(shift.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task A_driver_reads_their_own_shifts_and_nobody_elses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var first = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var second = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await ShiftApi.StartedAsync(client, first.Token, first.DriverId, cancellationToken);
        await ShiftApi.StartedAsync(client, second.Token, second.DriverId, cancellationToken);

        var mine = await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, first.Token, cancellationToken),
            cancellationToken);

        Assert.Equal([first.DriverId], mine.Select(row => row.GetProperty("driverId").GetInt32()).ToArray());

        var asked = await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(
                client,
                first.Token,
                cancellationToken,
                "?driverId=" + second.DriverId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            cancellationToken);

        Assert.Equal([first.DriverId], asked.Select(row => row.GetProperty("driverId").GetInt32()).ToArray());

        Assert.Equal(
            2,
            (await ShiftApi.RowsAsync(
                await ShiftApi.ListAsync(client, dispatcher, cancellationToken),
                cancellationToken)).Length);
    }

    [Fact]
    public async Task A_driver_may_not_read_edit_or_delete_another_drivers_shift()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var mine = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var theirs = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var shiftId = await ShiftApi.StartedAsync(
            client, theirs.Token, theirs.DriverId, cancellationToken);

        using (var read = await ShiftApi.GetAsync(client, mine.Token, shiftId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                read, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var edited = await ShiftApi.EditAsync(
                   client,
                   mine.Token,
                   shiftId,
                   cancellationToken,
                   startedAt: DateTimeOffset.UnixEpoch.AddYears(56)))
        {
            await FleetApi.AssertFailureAsync(
                edited, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var deleted = await ShiftApi.DeleteAsync(client, mine.Token, shiftId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                deleted, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var started = await ShiftApi.StartAsync(
                   client, mine.Token, theirs.DriverId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                started, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using var missing = await ShiftApi.GetAsync(client, mine.Token, 999_999, cancellationToken);

        await FleetApi.AssertFailureAsync(
            missing, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
    }

    [Fact]
    public async Task A_client_is_refused_every_shift_route()
    {
        // RequireScope would give a client (null, clientId), whose null driver half reads as unrestricted.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var customer = await FleetApi.TokenAsync(factory, client, UserRole.Client, cancellationToken);

        var shiftId = await ShiftApi.StartedAsync(
            client, driver.Token, driver.DriverId, cancellationToken);

        foreach (var attempt in Routes(client, customer, driver.DriverId, shiftId, cancellationToken))
        {
            using var response = await attempt;

            await FleetApi.AssertFailureAsync(
                response, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }
    }

    [Fact]
    public async Task An_anonymous_caller_is_refused_every_shift_route()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var shiftId = await ShiftApi.StartedAsync(
            client, driver.Token, driver.DriverId, cancellationToken);

        foreach (var attempt in Routes(client, token: null, driver.DriverId, shiftId, cancellationToken))
        {
            using var response = await attempt;

            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.Unauthorized,
                ErrorCode.AUTH_UNAUTHENTICATED,
                cancellationToken);
        }
    }

    [Theory]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Admin)]
    public async Task Dispatch_records_reads_corrects_and_deletes_another_drivers_shift(UserRole role)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var caller = await FleetApi.TokenAsync(factory, client, role, cancellationToken);
        var start = DateTimeOffset.UnixEpoch.AddYears(56);

        var shiftId = await ShiftApi.RecordedAsync(
            client, caller, driver.DriverId, start, start.AddHours(8), cancellationToken);

        using (var read = await ShiftApi.GetAsync(client, caller, shiftId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);

            var shift = await FleetApi.DataAsync(read, cancellationToken);

            Assert.Equal(driver.DriverId, shift.GetProperty("driverId").GetInt32());
            Assert.False(shift.GetProperty("isOpen").GetBoolean());
        }

        using (var edited = await ShiftApi.EditAsync(
                   client, caller, shiftId, cancellationToken, endedAt: start.AddHours(9)))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

            Assert.Equal(
                start.AddHours(9),
                (await FleetApi.DataAsync(edited, cancellationToken))
                    .GetProperty("endedAt")
                    .GetDateTimeOffset());
        }

        using (var deleted = await ShiftApi.DeleteAsync(client, caller, shiftId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.Empty(await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, caller, cancellationToken),
            cancellationToken));

        using var missing = await ShiftApi.GetAsync(client, caller, 999_999, cancellationToken);

        await FleetApi.AssertFailureAsync(
            missing, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
    }

    [Fact]
    public async Task The_driver_roster_says_who_is_on_duty_and_still_offers_everybody()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var working = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var resting = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await ShiftApi.StartedAsync(client, working.Token, working.DriverId, cancellationToken);

        var roster = await RosterAsync(client, dispatcher, cancellationToken);

        Assert.Equal(2, roster.Count);
        Assert.True(roster[working.DriverId]);
        Assert.False(roster[resting.DriverId]);

        using (var onDuty = await ShiftApi.ListOnDutyAsync(client, dispatcher, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, onDuty.StatusCode);

            Assert.Equal(
                [working.DriverId],
                (await FleetApi.DataAsync(onDuty, cancellationToken))
                    .EnumerateArray()
                    .Select(id => id.GetInt32())
                    .ToArray());
        }

        using (var ended = await ShiftApi.EndAsync(
                   client, working.Token, working.DriverId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        }

        Assert.False((await RosterAsync(client, dispatcher, cancellationToken))[working.DriverId]);
    }

    [Fact]
    public async Task Going_off_duty_before_the_shift_started_is_refused()
    {
        // Tokens are validated against the real clock, so moving the host clock back is safe.
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new FixedTimeProvider(Truncated(DateTimeOffset.UtcNow));

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, clock: clock);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var shiftId = await ShiftApi.RecordedAsync(
            client,
            dispatcher,
            driver.DriverId,
            clock.Now.AddMinutes(-1),
            endedAt: null,
            cancellationToken);

        clock.Now = clock.Now.AddHours(-2);

        using (var response = await ShiftApi.EndAsync(
                   client, driver.Token, driver.DriverId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.UnprocessableContent,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }

        using var read = await ShiftApi.GetAsync(client, dispatcher, shiftId, cancellationToken);

        Assert.True((await FleetApi.DataAsync(read, cancellationToken)).GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task Shift_instants_sent_with_a_local_offset_are_stored_at_offset_zero()
    {
        // The screens send local offsets, and Npgsql writes timestamptz only at offset zero.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var kyiv = TimeSpan.FromHours(2);
        var start = new DateTimeOffset(2026, 3, 10, 9, 0, 0, kyiv);
        int shiftId;

        using (var created = await ShiftApi.CreateAsync(
                   client, dispatcher, driver.DriverId, start, start.AddHours(8), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            var shift = await FleetApi.DataAsync(created, cancellationToken);
            var startedAt = shift.GetProperty("startedAt").GetDateTimeOffset();

            shiftId = shift.GetProperty("id").GetInt32();

            Assert.Equal(start, startedAt);
            Assert.Equal(TimeSpan.Zero, startedAt.Offset);
        }

        var moved = new DateTimeOffset(2026, 3, 10, 7, 30, 0, kyiv);

        using (var edited = await ShiftApi.EditAsync(
                   client,
                   dispatcher,
                   shiftId,
                   cancellationToken,
                   startedAt: moved,
                   endedAt: moved.AddHours(9)))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        }

        var openStart = Truncated(DateTimeOffset.UtcNow.AddHours(-1)).ToOffset(kyiv);

        var openId = await ShiftApi.RecordedAsync(
            client, dispatcher, driver.DriverId, openStart, endedAt: null, cancellationToken);

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var stored = await context.Shifts.AsNoTracking().SingleAsync(
            shift => shift.Id == shiftId, cancellationToken);

        Assert.Equal(moved, stored.StartedAt);
        Assert.Equal(TimeSpan.Zero, stored.StartedAt.Offset);
        Assert.Equal(moved.AddHours(9), stored.EndedAt);
        Assert.Equal(TimeSpan.Zero, stored.EndedAt!.Value.Offset);

        var open = await context.Shifts.AsNoTracking().SingleAsync(
            shift => shift.Id == openId, cancellationToken);

        Assert.Equal(openStart, open.StartedAt);
        Assert.Null(open.EndedAt);
    }

    [Fact]
    public async Task An_open_shift_may_not_start_in_the_future_but_a_rostered_one_may()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new FixedTimeProvider(Truncated(DateTimeOffset.UtcNow));

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, clock: clock);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var rostered = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var working = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        using (var refused = await ShiftApi.CreateAsync(
                   client,
                   dispatcher,
                   rostered.DriverId,
                   clock.Now.AddHours(1),
                   endedAt: null,
                   cancellationToken))
        {
            await AssertRefusedNamingAsync(refused, "startedAt", cancellationToken);
        }

        await ShiftApi.RecordedAsync(
            client,
            dispatcher,
            rostered.DriverId,
            clock.Now.AddDays(1),
            clock.Now.AddDays(1).AddHours(8),
            cancellationToken);

        var openId = await ShiftApi.RecordedAsync(
            client, dispatcher, working.DriverId, clock.Now.AddHours(-1), endedAt: null, cancellationToken);

        using (var refused = await ShiftApi.EditAsync(
                   client, dispatcher, openId, cancellationToken, startedAt: clock.Now.AddHours(2)))
        {
            await AssertRefusedNamingAsync(refused, "startedAt", cancellationToken);
        }

        var rows = await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Equal(2, rows.Length);
        Assert.Equal(
            clock.Now.AddHours(-1),
            rows.Single(row => row.GetProperty("id").GetInt32() == openId)
                .GetProperty("startedAt")
                .GetDateTimeOffset());
    }

    [Fact]
    public async Task Overlapping_shifts_for_one_driver_are_refused_and_touching_ones_are_not()
    {
        // Each shift is the half-open window [StartedAt, EndedAt ?? now), and two of one
        // driver's may not share an instant - on create, on edit, and against an open shift.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var other = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var start = DateTimeOffset.UnixEpoch.AddYears(56);

        var firstId = await ShiftApi.RecordedAsync(
            client, dispatcher, driver.DriverId, start, start.AddHours(8), cancellationToken);

        await AssertOverlapRefusedAsync(
            ShiftApi.CreateAsync(
                client, dispatcher, driver.DriverId, start.AddHours(4), start.AddHours(12), cancellationToken),
            cancellationToken);
        await AssertOverlapRefusedAsync(
            ShiftApi.CreateAsync(
                client, dispatcher, driver.DriverId, start.AddHours(-2), start.AddHours(1), cancellationToken),
            cancellationToken);

        // Touching is not overlapping: one ends exactly when the next starts.
        var nextId = await ShiftApi.RecordedAsync(
            client, dispatcher, driver.DriverId, start.AddHours(8), start.AddHours(16), cancellationToken);

        using (var unchanged = await ShiftApi.EditAsync(
                   client, dispatcher, firstId, cancellationToken, startedAt: start, endedAt: start.AddHours(8)))
        {
            Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        }

        using (var shrunk = await ShiftApi.EditAsync(
                   client, dispatcher, firstId, cancellationToken, startedAt: start.AddMinutes(10)))
        {
            Assert.Equal(HttpStatusCode.OK, shrunk.StatusCode);
        }

        await AssertOverlapRefusedAsync(
            ShiftApi.EditAsync(
                client, dispatcher, nextId, cancellationToken, startedAt: start.AddHours(7)),
            cancellationToken);

        // An open shift occupies time up to now, so a closed window inside that stretch collides.
        await ShiftApi.RecordedAsync(
            client, dispatcher, driver.DriverId, start.AddHours(20), endedAt: null, cancellationToken);

        await AssertOverlapRefusedAsync(
            ShiftApi.CreateAsync(
                client, dispatcher, driver.DriverId, start.AddHours(30), start.AddHours(31), cancellationToken),
            cancellationToken);

        await ShiftApi.RecordedAsync(
            client, dispatcher, other.DriverId, start.AddHours(4), start.AddHours(12), cancellationToken);

        Assert.Equal(
            3,
            (await ShiftApi.RowsAsync(
                await ShiftApi.ListAsync(client, dispatcher, cancellationToken, Filter(driver.DriverId)),
                cancellationToken)).Length);
    }

    [Fact]
    public async Task A_window_rostered_ahead_and_the_shift_being_worked_do_not_block_each_other()
    {
        // An open shift has claimed time up to now and no further. So a driver on duty today can be
        // rostered for tomorrow, and a driver rostered for tomorrow can still go on duty today.
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new FixedTimeProvider(Truncated(DateTimeOffset.UtcNow));

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, clock: clock);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var working = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var rostered = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await ShiftApi.StartedAsync(client, working.Token, working.DriverId, cancellationToken);
        await ShiftApi.RecordedAsync(
            client,
            dispatcher,
            working.DriverId,
            clock.Now.AddDays(1),
            clock.Now.AddDays(1).AddHours(8),
            cancellationToken);

        await ShiftApi.RecordedAsync(
            client,
            dispatcher,
            rostered.DriverId,
            clock.Now.AddDays(1),
            clock.Now.AddDays(1).AddHours(8),
            cancellationToken);
        await ShiftApi.StartedAsync(client, rostered.Token, rostered.DriverId, cancellationToken);

        await AssertOverlapRefusedAsync(
            ShiftApi.CreateAsync(
                client,
                dispatcher,
                working.DriverId,
                clock.Now.AddHours(-1),
                clock.Now.AddMinutes(30),
                cancellationToken),
            cancellationToken);
    }

    [Fact]
    public async Task Going_on_duty_inside_a_recorded_window_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new FixedTimeProvider(Truncated(DateTimeOffset.UtcNow));

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, clock: clock);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await ShiftApi.RecordedAsync(
            client,
            dispatcher,
            driver.DriverId,
            clock.Now.AddHours(-1),
            clock.Now.AddHours(1),
            cancellationToken);

        await AssertOverlapRefusedAsync(
            ShiftApi.StartAsync(client, driver.Token, driver.DriverId, cancellationToken),
            cancellationToken);

        clock.Now = clock.Now.AddHours(1);

        await ShiftApi.StartedAsync(client, driver.Token, driver.DriverId, cancellationToken);
    }

    [Fact]
    public async Task The_open_only_list_answers_the_running_shift_and_nothing_else()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var working = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var resting = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            await SeedShiftsAsync(context, new DriverId(working.DriverId), 2, cancellationToken);
            await SeedShiftsAsync(context, new DriverId(resting.DriverId), 2, cancellationToken);
        }

        var openId = await ShiftApi.StartedAsync(
            client, working.Token, working.DriverId, cancellationToken);

        var ahead = Truncated(DateTimeOffset.UtcNow.AddYears(1));

        await ShiftApi.RecordedAsync(
            client, dispatcher, resting.DriverId, ahead, ahead.AddHours(8), cancellationToken);

        const string openOnly = "?offset=0&limit=1&open=true";

        Assert.False((await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken, "?offset=0&limit=1"),
            cancellationToken)).Single().GetProperty("isOpen").GetBoolean());

        var everybody = await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken, openOnly),
            cancellationToken);

        Assert.Equal([openId], everybody.Select(row => row.GetProperty("id").GetInt32()).ToArray());
        Assert.True(everybody[0].GetProperty("isOpen").GetBoolean());

        var mine = await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, working.Token, cancellationToken, openOnly),
            cancellationToken);

        Assert.Equal([openId], mine.Select(row => row.GetProperty("id").GetInt32()).ToArray());

        Assert.Empty(await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, resting.Token, cancellationToken, openOnly),
            cancellationToken));
    }

    [Fact]
    public async Task A_driver_records_corrects_and_deletes_a_shift_of_their_own()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var stranger = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var start = DateTimeOffset.UnixEpoch.AddYears(56);

        var shiftId = await ShiftApi.RecordedAsync(
            client, driver.Token, driver.DriverId, start, start.AddHours(8), cancellationToken);

        using (var edited = await ShiftApi.EditAsync(
                   client, driver.Token, shiftId, cancellationToken, endedAt: start.AddHours(9)))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

            Assert.Equal(
                start.AddHours(9),
                (await FleetApi.DataAsync(edited, cancellationToken))
                    .GetProperty("endedAt")
                    .GetDateTimeOffset());
        }

        using (var deleted = await ShiftApi.DeleteAsync(
                   client, driver.Token, shiftId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.Empty(await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken));

        using var forged = await ShiftApi.CreateAsync(
            client, driver.Token, stranger.DriverId, start, start.AddHours(8), cancellationToken);

        await FleetApi.AssertFailureAsync(
            forged, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
    }

    [Fact]
    public async Task A_shift_for_a_driver_no_row_holds_is_a_404_rather_than_a_broken_key()
    {
        // FK violations are deliberately untranslated (a 500), so the service must answer a missing driver itself.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using (var started = await ShiftApi.StartAsync(client, dispatcher, 999_999, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                started, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using var recorded = await ShiftApi.CreateAsync(
            client,
            dispatcher,
            999_999,
            DateTimeOffset.UnixEpoch.AddYears(56),
            endedAt: null,
            cancellationToken);

        await FleetApi.AssertFailureAsync(
            recorded, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
    }

    [Fact]
    public async Task Dispatch_narrows_the_roster_to_one_driver_when_it_asks_to()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var first = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var second = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await ShiftApi.StartedAsync(client, first.Token, first.DriverId, cancellationToken);
        await ShiftApi.StartedAsync(client, second.Token, second.DriverId, cancellationToken);

        var narrowed = await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken, Filter(second.DriverId)),
            cancellationToken);

        Assert.Equal(
            [second.DriverId],
            narrowed.Select(row => row.GetProperty("driverId").GetInt32()).ToArray());
    }

    [Fact]
    public async Task A_drivers_page_counts_their_own_rows_however_many_somebody_else_has()
    {
        // The narrowing must be a WHERE before OFFSET and LIMIT: the driver's rows sit past the first 120.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var stranger = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        IReadOnlyList<int> mine;

        // Seeded through the context: 120 round trips would make this a throughput test.
        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            await SeedShiftsAsync(context, new DriverId(stranger.DriverId), 120, cancellationToken);
            mine = await SeedShiftsAsync(context, new DriverId(driver.DriverId), 3, cancellationToken);
        }

        var first = await IdsAsync(
            await ShiftApi.ListAsync(client, driver.Token, cancellationToken, "?offset=0&limit=2"),
            cancellationToken);

        Assert.Equal(mine.Take(2), first);

        var second = await IdsAsync(
            await ShiftApi.ListAsync(client, driver.Token, cancellationToken, "?offset=2&limit=2"),
            cancellationToken);

        Assert.Equal(mine.Skip(2), second);

        var filtered = await IdsAsync(
            await ShiftApi.ListAsync(
                client,
                dispatcher,
                cancellationToken,
                "?offset=1&limit=1&driverId="
                    + driver.DriverId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            cancellationToken);

        Assert.Equal([mine[1]], filtered);
    }

    [Fact]
    public async Task Shifts_come_back_newest_first()
    {
        // Every other list assertion here is order-insensitive.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        IReadOnlyList<int> newestFirst;

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            newestFirst = await SeedShiftsAsync(
                context, new DriverId(driver.DriverId), 4, cancellationToken);
        }

        Assert.Equal(
            newestFirst,
            await IdsAsync(
                await ShiftApi.ListAsync(client, driver.Token, cancellationToken),
                cancellationToken));
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    [InlineData("?offset=-1")]
    public async Task Paging_outside_the_bounds_is_refused_rather_than_run(string query)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using var response = await ShiftApi.ListAsync(client, dispatcher, cancellationToken, query);

        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.UnprocessableContent,
            ErrorCode.COMMON_VALIDATION_FAILED,
            cancellationToken);
    }

    [Fact]
    public async Task Recording_a_shift_for_a_driver_on_duty_is_allowed_closed_and_refused_open()
    {
        // Only an open shift conflicts with an existing open one; a closed correction is still written.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await ShiftApi.StartedAsync(client, driver.Token, driver.DriverId, cancellationToken);

        var earlier = DateTimeOffset.UnixEpoch.AddYears(56);

        await ShiftApi.RecordedAsync(
            client,
            dispatcher,
            driver.DriverId,
            earlier,
            earlier.AddHours(8),
            cancellationToken);

        using (var second = await ShiftApi.CreateAsync(
                   client,
                   dispatcher,
                   driver.DriverId,
                   earlier.AddDays(1),
                   endedAt: null,
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                second, HttpStatusCode.Conflict, ErrorCode.SHIFT_ALREADY_OPEN, cancellationToken);
        }

        var rows = await ShiftApi.RowsAsync(
            await ShiftApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Equal(2, rows.Length);
        Assert.Single(rows, row => row.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task A_driver_is_refused_the_fleet_wide_on_duty_feed()
    {
        // The only route guarded by RequireRole; swapping it to RequireShiftScope would show drivers the fleet roster.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        await ShiftApi.StartedAsync(client, driver.Token, driver.DriverId, cancellationToken);

        using var response = await ShiftApi.ListOnDutyAsync(client, driver.Token, cancellationToken);

        await FleetApi.AssertFailureAsync(
            response, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
    }

    /// <summary>An instant truncated to the microsecond PostgreSQL stores.</summary>
    private static DateTimeOffset Truncated(DateTimeOffset instant) =>
        new(instant.Ticks - (instant.Ticks % 10), instant.Offset);

    private static async Task AssertRefusedNamingAsync(
        HttpResponseMessage response,
        string field,
        CancellationToken cancellationToken)
    {
        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.UnprocessableContent,
            ErrorCode.COMMON_VALIDATION_FAILED,
            cancellationToken);

        var fields = (await FleetApi.ReadAsync(response, cancellationToken))
            .GetProperty("error")
            .GetProperty("fields");

        Assert.Equal([field], fields.EnumerateObject().Select(entry => entry.Name).ToArray());
    }

    private static async Task AssertOverlapRefusedAsync(
        Task<HttpResponseMessage> attempt,
        CancellationToken cancellationToken)
    {
        using var response = await attempt;

        await FleetApi.AssertFailureAsync(
            response, HttpStatusCode.Conflict, ErrorCode.SHIFT_OVERLAPS_EXISTING, cancellationToken);
    }

    private static string Filter(int driverId) =>
        "?driverId=" + driverId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // All closed: the index allows only one open shift per driver.
    private static async Task<IReadOnlyList<int>> SeedShiftsAsync(
        AppDbContext context,
        DriverId driverId,
        int count,
        CancellationToken cancellationToken)
    {
        var origin = DateTimeOffset.UnixEpoch.AddYears(56);

        var shifts = Enumerable
            .Range(0, count)
            .Select(index => new Shift
            {
                DriverId = driverId,
                StartedAt = origin.AddHours(index * 2),
                EndedAt = origin.AddHours((index * 2) + 1),
            })
            .ToArray();

        context.Shifts.AddRange(shifts);

        await context.SaveChangesAsync(cancellationToken);

        return [.. shifts.Reverse().Select(shift => shift.Id)];
    }

    private static async Task<int[]> IdsAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        using (response)
        {
            return
            [
                .. (await ShiftApi.RowsAsync(response, cancellationToken))
                    .Select(row => row.GetProperty("id").GetInt32()),
            ];
        }
    }

    private static async Task<Dictionary<int, bool>> RosterAsync(
        HttpClient client,
        string dispatcherToken,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/drivers", dispatcherToken, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await FleetApi.ItemsAsync(response, cancellationToken))
            .EnumerateArray()
            .ToDictionary(
                driver => driver.GetProperty("id").GetInt32(),
                driver => driver.GetProperty("onDuty").GetBoolean());
    }

    private static IEnumerable<Task<HttpResponseMessage>> Routes(
        HttpClient client,
        string? token,
        int driverId,
        int shiftId,
        CancellationToken cancellationToken)
    {
        yield return ShiftApi.ListAsync(client, token, cancellationToken);
        yield return ShiftApi.GetAsync(client, token, shiftId, cancellationToken);
        yield return ShiftApi.ListOnDutyAsync(client, token, cancellationToken);
        yield return ShiftApi.StartAsync(client, token, driverId, cancellationToken);
        yield return ShiftApi.EndAsync(client, token, driverId, cancellationToken);
        yield return ShiftApi.CreateAsync(
            client,
            token,
            driverId,
            DateTimeOffset.UnixEpoch.AddYears(56),
            endedAt: null,
            cancellationToken);
        yield return ShiftApi.EditAsync(
            client,
            token,
            shiftId,
            cancellationToken,
            startedAt: DateTimeOffset.UnixEpoch.AddYears(56));
        yield return ShiftApi.DeleteAsync(client, token, shiftId, cancellationToken);
    }
}
