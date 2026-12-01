using System.Net;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Notifications;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Notifications;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Notifications;

public class NotificationLogTests(PostgresFixture postgres)
{
    private const int Maximum = ListNotificationAttemptsQueryValidator.MaximumLimit;

    [Fact]
    public async Task An_administrator_reads_every_attempt_newest_first()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var sender = new FakeEmailSender();

        // Stopped, so both attempts share an instant and only the id tie-break can order them. Stopped at
        // now, because the handler validates tokens against the real clock.
        var clock = new FixedTimeProvider(DateTimeOffset.UtcNow);

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(new FakeGeocoder(), sender),
            clock);

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var customer = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: customer.ClientId),
            cancellationToken);

        await AdvanceAsync(client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken);
        await OutboundPorts.DrainAsync(factory, cancellationToken);

        await AdvanceAsync(client, dispatcher, deliveryId, DeliveryStatus.Delivered, cancellationToken);
        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        using var response = await ReadLogAsync(client, admin, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rows = (await FleetApi.ItemsAsync(response, cancellationToken)).EnumerateArray().ToArray();

        Assert.Equal(2, rows.Length);

        Assert.Equal(
            rows[0].GetProperty("attemptedAt").GetString(),
            rows[1].GetProperty("attemptedAt").GetString());

        Assert.True(rows[0].GetProperty("id").GetInt32() > rows[1].GetProperty("id").GetInt32());

        foreach (var row in rows)
        {
            Assert.Equal(deliveryId, row.GetProperty("deliveryId").GetInt32());
            Assert.Equal(customer.Email, row.GetProperty("recipient").GetString());

            Assert.Equal(
                nameof(NotificationKind.StatusChange),
                row.GetProperty("kind").GetString());
            Assert.Equal(
                nameof(NotificationOutcome.Sent),
                row.GetProperty("outcome").GetString());
        }

        Assert.Equal(2, sender.Sent.Count);
    }

    [Fact]
    public async Task The_log_answers_one_page_and_the_offset_reaches_the_second()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(new FakeGeocoder(), new FakeEmailSender()));

        using var client = factory.CreateClient();

        var written = await SeedAttemptsAsync(factory, Maximum + (Maximum / 2), cancellationToken);

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        var first = await IdsAsync(client, admin, query: string.Empty, cancellationToken);

        Assert.Equal(Enumerable.Reverse(written).Take(Maximum), first);

        var second = await IdsAsync(
            client, admin, $"?offset={Maximum}&limit={Maximum}", cancellationToken);

        Assert.Equal(Enumerable.Reverse(written).Skip(Maximum), second);
    }

    // Maximum + 1 rather than a literal, so the case stays invalid if the maximum grows.
    [Theory]
    [InlineData(null, 0)]
    [InlineData(null, Maximum + 1)]
    [InlineData(-1, null)]
    public async Task A_page_outside_the_bounds_is_refused_before_any_query(int? offset, int? limit)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var query = string.Concat(
            offset is { } skip ? $"offset={skip}" : string.Empty,
            offset is not null && limit is not null ? "&" : string.Empty,
            limit is { } take ? $"limit={take}" : string.Empty);

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(new FakeGeocoder(), new FakeEmailSender()));

        using var client = factory.CreateClient();

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        using var refused = await ReadLogAsync(client, admin, cancellationToken, "?" + query);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.UnprocessableEntity,
            ErrorCode.COMMON_VALIDATION_FAILED,
            cancellationToken);
    }

    [Fact]
    public async Task A_dispatcher_is_refused_whatever_page_they_ask_for()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(new FakeGeocoder(), new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        foreach (var query in new[] { string.Empty, $"?offset=0&limit={Maximum}", "?limit=0" })
        {
            using var response = await ReadLogAsync(client, dispatcher, cancellationToken, query);

            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }
    }

    [Fact]
    public async Task An_empty_log_is_an_empty_list_rather_than_a_refusal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(new FakeGeocoder(), new FakeEmailSender()));

        using var client = factory.CreateClient();

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        using var response = await ReadLogAsync(client, admin, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await FleetApi.ItemsAsync(response, cancellationToken)).EnumerateArray());
    }

    [Fact]
    public async Task Nobody_but_an_administrator_can_reach_the_log()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(new FakeGeocoder(), new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var customer = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        foreach (var token in new[] { dispatcher, driver.Token, customer.Token })
        {
            using var response = await ReadLogAsync(client, token, cancellationToken);

            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }
    }

    [Fact]
    public async Task An_anonymous_caller_is_told_to_sign_in_rather_than_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(new FakeGeocoder(), new FakeEmailSender()));

        using var client = factory.CreateClient();

        using var response = await ReadLogAsync(client, token: null, cancellationToken);

        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.Unauthorized,
            ErrorCode.AUTH_UNAUTHENTICATED,
            cancellationToken);
    }

    private static async Task AdvanceAsync(
        HttpClient client,
        string token,
        int deliveryId,
        DeliveryStatus status,
        CancellationToken cancellationToken)
    {
        using var response = await DeliveryApi.ChangeStatusAsync(
            client,
            token,
            deliveryId,
            status,
            cancellationToken,

            // Delivered needs a proof or a note; the note needs no object store.
            note: status == DeliveryStatus.Delivered ? "Передано отримувачу" : null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> ReadLogAsync(
        HttpClient client,
        string? token,
        CancellationToken cancellationToken,
        string query = "") =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            "/api/notifications" + query,
            token,
            body: null,
            cancellationToken);

    private static async Task<int[]> IdsAsync(
        HttpClient client,
        string token,
        string query,
        CancellationToken cancellationToken)
    {
        using var response = await ReadLogAsync(client, token, cancellationToken, query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return
        [
            .. (await FleetApi.ItemsAsync(response, cancellationToken))
                .EnumerateArray()
                .Select(row => row.GetProperty("id").GetInt32()),
        ];
    }

    private static async Task<IReadOnlyList<int>> SeedAttemptsAsync(
        ApiFactory factory,
        int count,
        CancellationToken cancellationToken)
    {
        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var delivery = Seed.NewDelivery();

        context.Deliveries.Add(delivery);

        await context.SaveChangesAsync(cancellationToken);

        var start = new DateTimeOffset(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

        var attempts = Enumerable
            .Range(0, count)
            .Select(index => new NotificationAttempt
            {
                DeliveryId = delivery.Id,
                Kind = NotificationKind.StatusChange,
                Recipient = $"client{index}@drivetrack.test",
                AttemptedAt = start.AddMinutes(index),
                Outcome = NotificationOutcome.Sent,
            })
            .ToArray();

        context.NotificationAttempts.AddRange(attempts);
        await context.SaveChangesAsync(cancellationToken);

        return [.. attempts.Select(attempt => attempt.Id)];
    }
}
