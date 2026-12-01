using System.Net;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Integration.Tests.Deliveries;

public class DeliveryStatusTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_legal_transition_moves_the_delivery_and_writes_one_entry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var response = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var entry = await FleetApi.DataAsync(response, cancellationToken);

            Assert.Equal(
                nameof(DeliveryStatus.Pending),
                entry.GetProperty("previousStatus").GetString());
            Assert.Equal(
                nameof(DeliveryStatus.InTransit),
                entry.GetProperty("newStatus").GetString());

            Assert.Equal(nameof(UserRole.Dispatcher), entry.GetProperty("actorRole").GetString());
            Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("actorName").GetString()));
            Assert.Equal(JsonValueKind.Null, entry.GetProperty("note").ValueKind);
        }

        Assert.Equal(
            nameof(DeliveryStatus.InTransit),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));

        var entries = await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Single(entries);

        // Offset zero rules out a local clock; DateTimeOffset.UtcNow is barred separately by PersistenceContractTests.
        var occurredAt = entries[0].GetProperty("occurredAt").GetDateTimeOffset();

        Assert.Equal(TimeSpan.Zero, occurredAt.Offset);
    }

    [Fact]
    public async Task A_change_and_its_note_land_on_the_same_entry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        using (var moved = await DeliveryApi.ChangeStatusAsync(
                   client, driver.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        }

        using (var failed = await DeliveryApi.ChangeStatusAsync(
                   client,
                   driver.Token,
                   deliveryId,
                   DeliveryStatus.Failed,
                   cancellationToken,
                   note: "Нікого не було вдома"))
        {
            Assert.Equal(HttpStatusCode.OK, failed.StatusCode);

            var entry = await FleetApi.DataAsync(failed, cancellationToken);

            Assert.Equal(nameof(DeliveryStatus.InTransit), entry.GetProperty("previousStatus").GetString());
            Assert.Equal(nameof(DeliveryStatus.Failed), entry.GetProperty("newStatus").GetString());
            Assert.Equal("Нікого не було вдома", entry.GetProperty("note").GetString());
        }
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending, DeliveryStatus.Delivered)]
    [InlineData(DeliveryStatus.Pending, DeliveryStatus.Failed)]
    [InlineData(DeliveryStatus.InTransit, DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.Delivered, DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.Delivered, DeliveryStatus.Failed)]
    [InlineData(DeliveryStatus.InTransit, DeliveryStatus.InTransit)]
    public async Task An_illegal_transition_is_a_conflict_that_writes_nothing(
        DeliveryStatus from,
        DeliveryStatus requested)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await WalkAsync(client, dispatcher, deliveryId, from, cancellationToken);

        var before = await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken);

        using (var refused = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, deliveryId, requested, cancellationToken, note: "Спробуймо"))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_INVALID_STATUS_TRANSITION,
                cancellationToken);
        }

        Assert.Equal(
            from.ToString(),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));

        var after = await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal(before.Length, after.Length);
    }

    [Fact]
    public async Task An_illegal_move_to_Delivered_is_refused_by_the_lifecycle_and_not_by_FR120()
    {
        // The transition table answers first: asking for proof of an uncollected parcel would be useless advice.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var refused = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, deliveryId, DeliveryStatus.Delivered, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_INVALID_STATUS_TRANSITION,
                cancellationToken);
        }

        Assert.Equal(
            nameof(DeliveryStatus.Pending),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));
    }

    [Theory]
    // No status: without a rule it would bind to Pending and produce a confusing 409.
    [InlineData(false)]
    // JsonStringEnumConverter allows integer values, so this deserializes rather than failing to bind.
    [InlineData(true)]
    public async Task A_status_the_system_does_not_have_is_a_refusal_naming_the_field(bool undefined)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        object body = undefined ? new { status = 42 } : new { note = "Без стану" };

        using (var refused = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   $"/api/deliveries/{deliveryId}/status",
                   dispatcher,
                   body,
                   cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);

            var envelope = await FleetApi.ReadAsync(refused, cancellationToken);

            Assert.True(
                envelope.GetProperty("error").GetProperty("fields").TryGetProperty("status", out _),
                "The refusal named no field, so a form has nothing to attach it to.");
        }

        Assert.Equal(
            nameof(DeliveryStatus.Pending),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));

        Assert.Empty(await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken));
    }

    [Fact]
    public async Task A_note_on_a_status_change_is_bounded_by_the_same_column()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var refused = await DeliveryApi.ChangeStatusAsync(
                   client,
                   dispatcher,
                   deliveryId,
                   DeliveryStatus.InTransit,
                   cancellationToken,
                   note: new string('я', 1001)))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }

        Assert.Equal(
            nameof(DeliveryStatus.Pending),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));

        using (var accepted = await DeliveryApi.ChangeStatusAsync(
                   client,
                   dispatcher,
                   deliveryId,
                   DeliveryStatus.InTransit,
                   cancellationToken,

                   // Padded, because the service stores the trimmed text: a note that fits once
                   // trimmed must not be refused for whitespace that is never written.
                   note: "  " + new string('я', 1000) + "  "))
        {
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

            var entry = await FleetApi.DataAsync(accepted, cancellationToken);

            Assert.Equal(1000, entry.GetProperty("note").GetString()!.Length);
        }
    }

    [Fact]
    public async Task A_token_whose_account_is_gone_is_unauthenticated_rather_than_a_server_error()
    {
        // A deleted dispatcher's token still works; the entry's actor FK would fail with 23503, a 500.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        var email = FleetApi.UniqueEmail();
        int userId;

        using (var created = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/dispatchers",
                   admin,
                   new { firstName = "Ігор", lastName = "Ковальчук", email, password = FleetApi.Password },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            userId = (await FleetApi.DataAsync(created, cancellationToken))
                .GetProperty("userId")
                .GetInt32();
        }

        var stale = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, stale, DeliveryApi.NewDelivery(), cancellationToken);

        using (var deleted = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Delete,
                   $"/api/dispatchers/{userId}",
                   admin,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using (var refused = await DeliveryApi.ChangeStatusAsync(
                   client, stale, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            // 401 rather than 403: the account is gone, and session expiry branches on this code.
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Unauthorized,
                ErrorCode.AUTH_UNAUTHENTICATED,
                cancellationToken);
        }

        Assert.Equal(
            nameof(DeliveryStatus.Pending),
            await DeliveryApi.StatusAsync(client, admin, deliveryId, cancellationToken));

        Assert.Empty(await DeliveryApi.EntriesAsync(client, admin, deliveryId, cancellationToken));
    }

    [Fact]
    public async Task A_failed_delivery_goes_back_on_the_road()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await WalkAsync(client, dispatcher, deliveryId, DeliveryStatus.Failed, cancellationToken);

        using (var retried = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, retried.StatusCode);

            var entry = await FleetApi.DataAsync(retried, cancellationToken);

            Assert.Equal(nameof(DeliveryStatus.Failed), entry.GetProperty("previousStatus").GetString());
            Assert.Equal(nameof(DeliveryStatus.InTransit), entry.GetProperty("newStatus").GetString());
        }
    }

    [Fact]
    public async Task The_timeline_reads_oldest_first()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await WalkAsync(client, dispatcher, deliveryId, DeliveryStatus.Delivered, cancellationToken);

        var entries = await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal(
            [nameof(DeliveryStatus.InTransit), nameof(DeliveryStatus.Delivered)],
            entries.Select(entry => entry.GetProperty("newStatus").GetString()).ToArray());
    }

    [Fact]
    public async Task A_driver_may_advance_their_own_delivery_and_not_another_drivers()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var mine = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var theirs = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: mine.DriverId),
            cancellationToken);

        using (var refused = await DeliveryApi.ChangeStatusAsync(
                   client, theirs.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        Assert.Equal(
            nameof(DeliveryStatus.Pending),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));

        Assert.Empty(await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken));

        using (var allowed = await DeliveryApi.ChangeStatusAsync(
                   client, mine.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }
    }

    [Fact]
    public async Task A_driver_may_not_advance_an_unassigned_delivery()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using var refused = await DeliveryApi.ChangeStatusAsync(
            client, driver.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
    }

    [Fact]
    public async Task A_client_may_never_change_a_status_even_on_their_own_delivery()
    {
        // The client's scope admits this row, so a visibility-based rule would let them move it.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var owner = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: owner.ClientId),
            cancellationToken);

        using var refused = await DeliveryApi.ChangeStatusAsync(
            client, owner.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
    }

    [Fact]
    public async Task An_anonymous_caller_is_refused_on_every_route()
    {
        // 401 rather than 403 on all three: no usable credentials were presented, and the
        // session-expiry flow branches on that single code.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var status = await DeliveryApi.ChangeStatusAsync(
                   client, token: null, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, status.StatusCode);
        }

        using (var note = await DeliveryApi.AddNoteAsync(
                   client, token: null, deliveryId, "Спроба", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, note.StatusCode);
        }

        using var timeline = await DeliveryApi.TimelineAsync(
            client, token: null, deliveryId, cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, timeline.StatusCode);
    }

    [Fact]
    public async Task An_id_no_row_holds_answers_by_what_the_caller_could_have_been_told()
    {
        // Guard order: dispatch learns the row is missing, while a driver is refused first so they can't probe ids.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        using (var missing = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, 987_654_321, DeliveryStatus.InTransit, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                missing, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using var refused = await DeliveryApi.ChangeStatusAsync(
            client, driver.Token, 987_654_321, DeliveryStatus.InTransit, cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
    }

    [Fact]
    public async Task A_client_may_note_their_own_delivery_without_changing_its_status()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var owner = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: owner.ClientId),
            cancellationToken);

        using (var response = await DeliveryApi.AddNoteAsync(
                   client, owner.Token, deliveryId, "  Зателефонуйте перед приїздом  ", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var entry = await FleetApi.DataAsync(response, cancellationToken);

            Assert.Equal(JsonValueKind.Null, entry.GetProperty("previousStatus").ValueKind);
            Assert.Equal(JsonValueKind.Null, entry.GetProperty("newStatus").ValueKind);
            Assert.Equal("Зателефонуйте перед приїздом", entry.GetProperty("note").GetString());
            Assert.Equal(nameof(UserRole.Client), entry.GetProperty("actorRole").GetString());
        }

        Assert.Equal(
            nameof(DeliveryStatus.Pending),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));
    }

    [Fact]
    public async Task An_actor_whose_name_is_wider_than_the_snapshot_still_writes_an_entry()
    {
        // First and last name together can exceed the snapshot column (22001 would be a 500), so the write truncates.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var owner = await DeliveryApi.ClientAsync(
            client,
            dispatcher,
            cancellationToken,
            firstName: new string('О', 100),
            lastName: new string('П', 100));

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: owner.ClientId),
            cancellationToken);

        using (var response = await DeliveryApi.AddNoteAsync(
                   client, owner.Token, deliveryId, "Будь ласка, зателефонуйте", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var timeline = await DeliveryApi.TimelineAsync(
            client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, timeline.StatusCode);

        var actorName = (await FleetApi.DataAsync(timeline, cancellationToken))
            .EnumerateArray()
            .Single()
            .GetProperty("actorName")
            .GetString();

        Assert.Equal(TimelineEntry.ActorDisplayNameMaximumLength, actorName?.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_note_is_refused_before_any_write(string? note)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var refused = await DeliveryApi.AddNoteAsync(
                   client, dispatcher, deliveryId, note, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);

            var envelope = await FleetApi.ReadAsync(refused, cancellationToken);

            Assert.True(
                envelope.GetProperty("error").GetProperty("fields").TryGetProperty("note", out _),
                "The refusal named no field, so a form has nothing to attach it to.");
        }

        Assert.Empty(await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken));
    }

    [Fact]
    public async Task A_note_the_length_of_the_column_is_accepted_and_one_character_more_is_not()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var accepted = await DeliveryApi.AddNoteAsync(
                   client, dispatcher, deliveryId, new string('я', 1000), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }

        using var refused = await DeliveryApi.AddNoteAsync(
            client, dispatcher, deliveryId, new string('я', 1001), cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.UnprocessableEntity,
            ErrorCode.COMMON_VALIDATION_FAILED,
            cancellationToken);

        Assert.Single(await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken));
    }

    [Fact]
    public async Task A_delivery_a_caller_may_not_see_is_not_there_as_far_as_they_are_concerned()
    {
        // 404, not 403, for another client's delivery on both write and read, so nothing is disclosed.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var owner = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var stranger = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: owner.ClientId),
            cancellationToken);

        using (var note = await DeliveryApi.AddNoteAsync(
                   client, stranger.Token, deliveryId, "Чуже", cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                note, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using (var read = await DeliveryApi.TimelineAsync(
                   client, stranger.Token, deliveryId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                read, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using var driverRead = await DeliveryApi.TimelineAsync(
            client, driver.Token, deliveryId, cancellationToken);

        await FleetApi.AssertFailureAsync(
            driverRead, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
    }

    [Fact]
    public async Task Dispatch_is_told_the_actor_and_the_two_narrowed_roles_are_not()
    {
        // actor_name is never null in the column, so null on the wire always means withheld.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var owner = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: owner.ClientId),
            cancellationToken);

        using (var moved = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        }

        var seenByDispatch = await DeliveryApi.EntriesAsync(
            client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal(
            "Диспетчер Тестовий",
            Assert.Single(seenByDispatch).GetProperty("actorName").GetString());

        foreach (var token in new[] { driver.Token, owner.Token })
        {
            var narrowed = await DeliveryApi.EntriesAsync(client, token, deliveryId, cancellationToken);

            var entry = Assert.Single(narrowed);

            Assert.Equal(JsonValueKind.Null, entry.GetProperty("actorName").ValueKind);
            Assert.Equal(nameof(UserRole.Dispatcher), entry.GetProperty("actorRole").GetString());
            Assert.Equal(nameof(DeliveryStatus.InTransit), entry.GetProperty("newStatus").GetString());
        }
    }

    [Fact]
    public async Task A_deleted_actor_leaves_the_entry_standing()
    {
        // Set-null on the actor: restrict would make users undeletable, cascade would erase history.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        using (var moved = await DeliveryApi.ChangeStatusAsync(
                   client, driver.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        }

        using (var deleted = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Delete,
                   $"/api/drivers/{driver.DriverId}",
                   dispatcher,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        }

        var entry = Assert.Single(
            await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken));

        Assert.Equal("Тарас Шевченко", entry.GetProperty("actorName").GetString());
        Assert.Equal(nameof(UserRole.Driver), entry.GetProperty("actorRole").GetString());

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var stored = await context.TimelineEntries
            .AsNoTracking()
            .SingleAsync(row => row.DeliveryId == deliveryId, cancellationToken);

        Assert.Null(stored.ActorUserId);
        Assert.Equal(UserRole.Driver, stored.ActorRole);
    }

    [Fact]
    public async Task Nothing_outside_the_status_route_writes_a_timeline_entry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var edited = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new { packageDetails = "Дві палети" },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        }

        Assert.Empty(await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken));
    }

    private static async Task WalkAsync(
        HttpClient client,
        string dispatcherToken,
        int deliveryId,
        DeliveryStatus target,
        CancellationToken cancellationToken)
    {
        if (target == DeliveryStatus.Pending)
        {
            return;
        }

        await MoveAsync(client, dispatcherToken, deliveryId, DeliveryStatus.InTransit, cancellationToken);

        if (target != DeliveryStatus.InTransit)
        {
            await MoveAsync(client, dispatcherToken, deliveryId, target, cancellationToken);
        }
    }

    private static async Task MoveAsync(
        HttpClient client,
        string dispatcherToken,
        int deliveryId,
        DeliveryStatus status,
        CancellationToken cancellationToken)
    {
        using var response = await DeliveryApi.ChangeStatusAsync(
            client,
            dispatcherToken,
            deliveryId,
            status,
            cancellationToken,

            // Delivered needs a proof or a note; the walk has no proof, so it sends a note.
            note: status == DeliveryStatus.Delivered ? "Передано отримувачу" : null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
