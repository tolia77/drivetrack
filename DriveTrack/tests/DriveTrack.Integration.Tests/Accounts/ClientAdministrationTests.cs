using System.Globalization;
using System.Net;
using System.Text.Json;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Accounts;

public class ClientAdministrationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_admin_reads_every_client_with_their_name_email_and_phone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var first = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена", phoneNumber: "+380441234567");
        var second = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Марія", phoneNumber: "+380509876543");

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, "/api/clients", admin, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rows = (await AdministrationApi.ReadAsync(response, cancellationToken)).GetProperty("data").GetProperty("items");

        var one = Row(rows, first.UserId);
        var two = Row(rows, second.UserId);

        Assert.Equal("Олена", one.GetProperty("firstName").GetString());
        Assert.Equal(first.Email, one.GetProperty("email").GetString());
        Assert.Equal("+380441234567", one.GetProperty("phoneNumber").GetString());

        Assert.Equal("Марія", two.GetProperty("firstName").GetString());
        Assert.Equal("+380509876543", two.GetProperty("phoneNumber").GetString());

        Assert.True(one.GetProperty("clientId").GetInt32() > 0);
    }

    [Fact]
    public async Task A_dispatcher_reads_the_same_roster()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var dispatcher = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);

        var token = await AdministrationApi.SignInAsync(
            client, dispatcher.Email, AdministrationApi.Password, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, "/api/clients", token, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rows = (await AdministrationApi.ReadAsync(response, cancellationToken)).GetProperty("data").GetProperty("items");

        Assert.Equal(subject.Email, Row(rows, subject.UserId).GetProperty("email").GetString());

        using var detail = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, Route(subject.UserId), token, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal(
            subject.Email,
            (await AdministrationApi.ReadAsync(detail, cancellationToken))
                .GetProperty("data").GetProperty("email").GetString());
    }

    [Fact]
    public async Task The_roster_is_ordered_by_surname_rather_than_by_insertion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var later = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена", lastName: "Яремчук");
        var earlier = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Марія", lastName: "Андрієнко");

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, "/api/clients", admin, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var ids = (await AdministrationApi.ReadAsync(response, cancellationToken))
            .GetProperty("data")
            .GetProperty("items")
            .EnumerateArray()
            .Select(row => row.GetProperty("userId").GetInt32())
            .ToArray();

        var earlierAt = Array.IndexOf(ids, earlier.UserId);
        var laterAt = Array.IndexOf(ids, later.UserId);

        Assert.True(earlierAt >= 0 && laterAt >= 0, "The roster is missing one of the two clients.");

        Assert.True(
            earlierAt < laterAt,
            "The roster is ordered by insertion rather than by surname.");
    }

    [Fact]
    public async Task A_client_is_refused_the_roster_and_told_nothing_about_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, "/api/clients", token, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AdministrationApi.AssertFailureAsync(response, ErrorCode.AUTH_FORBIDDEN, cancellationToken);

        var body = await AdministrationApi.BodyAsync(response, cancellationToken);

        Assert.DoesNotContain(subject.Email, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_anonymous_caller_is_unauthenticated_rather_than_forbidden()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, "/api/clients", token: null, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AdministrationApi.AssertFailureAsync(
            response, ErrorCode.AUTH_UNAUTHENTICATED, cancellationToken);
    }

    [Fact]
    public async Task An_admin_edits_only_the_fields_the_body_carries()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена", lastName: "Петренко");
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Patch,
            Route(subject.UserId),
            admin,
            new { firstName = "Оксана", phoneNumber = "+380671112233" },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = (await AdministrationApi.ReadAsync(response, cancellationToken)).GetProperty("data");

        Assert.Equal("Оксана", updated.GetProperty("firstName").GetString());
        Assert.Equal("Петренко", updated.GetProperty("lastName").GetString());
        Assert.Equal("+380671112233", updated.GetProperty("phoneNumber").GetString());

        using (var read = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            // Read back: the phone number is set on the tracked row, so the response shows it even if nothing was committed.
            new { phoneNumber = "  +380509876543  " }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        var stored = await GetAsync(client, admin, subject.UserId, cancellationToken);

        Assert.Equal("+380509876543", stored.GetProperty("phoneNumber").GetString());
        Assert.Equal("Оксана", stored.GetProperty("firstName").GetString());

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task An_omitted_email_leaves_the_address_alone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена");
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { firstName = "Оксана" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            Assert.Equal(
                subject.Email,
                (await AdministrationApi.ReadAsync(response, cancellationToken))
                    .GetProperty("data").GetProperty("email").GetString());
        }

        Assert.Equal(
            subject.Email,
            (await GetAsync(client, admin, subject.UserId, cancellationToken))
                .GetProperty("email").GetString());

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task An_omitted_field_and_a_null_one_are_different_requests()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена");
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { phoneNumber = "+380671112233" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal("Олена", (await GetAsync(client, admin, subject.UserId, cancellationToken))
            .GetProperty("firstName").GetString());

        using (var response = await SendRawAsync(
            client, Route(subject.UserId), admin, """{"firstName":null}""", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

            var fields = (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("error")
                .GetProperty("fields");

            Assert.True(fields.TryGetProperty("firstName", out _));
        }

        Assert.Equal("Олена", (await GetAsync(client, admin, subject.UserId, cancellationToken))
            .GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task An_admin_replaces_a_client_password_and_the_old_one_stops_working()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { password = "New-Passw0rd" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, "New-Passw0rd", cancellationToken));

        Assert.Equal(
            0L,
            await AdministrationApi.CountAsync(
                factory,
                "asp_net_users",
                $"id = {subject.UserId} AND password_hash LIKE '%New-Passw0rd%'",
                cancellationToken));
    }

    [Fact]
    public async Task A_refused_edit_writes_nothing_at_all()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена");
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { firstName = "Оксана", phoneNumber = "044 12" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

            var error = (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("error");

            Assert.Equal(
                nameof(ErrorCode.COMMON_VALIDATION_FAILED),
                error.GetProperty("code").GetString());

            var message = error.GetProperty("fields").GetProperty("phoneNumber")[0].GetString();

            Assert.False(string.IsNullOrWhiteSpace(message));
            Assert.DoesNotContain(
                nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID), message, StringComparison.Ordinal);
        }

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { password = "short" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

            var fields = (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("error")
                .GetProperty("fields");

            Assert.True(fields.TryGetProperty("password", out _));
        }

        Assert.Equal("Олена", (await GetAsync(client, admin, subject.UserId, cancellationToken))
            .GetProperty("firstName").GetString());
        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task A_dispatcher_may_read_the_roster_and_may_not_change_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена");
        var dispatcher = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);

        var token = await AdministrationApi.SignInAsync(
            client, dispatcher.Email, AdministrationApi.Password, cancellationToken);

        using (var edit = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), token,
            new { firstName = "Оксана" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
            await AdministrationApi.AssertFailureAsync(edit, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var delete = await AdministrationApi.SendAsync(
            client, HttpMethod.Delete, Route(subject.UserId), token, body: null, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        }

        Assert.Equal("Олена", (await GetAsync(client, admin, subject.UserId, cancellationToken))
            .GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task Deleting_a_client_takes_the_account_and_the_reviews_and_leaves_the_deliveries()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        var row = await GetAsync(client, admin, subject.UserId, cancellationToken);
        var clientId = new ClientId(row.GetProperty("clientId").GetInt32());

        int deliveryId;

        await using (var context = await factory.Database.CreateContextAsync(cancellationToken))
        {
            var delivery = await Seed.DeliveryAsync(context, cancellationToken, clientId);

            context.Reviews.Add(new Review
            {
                DeliveryId = delivery.Id,
                ClientId = clientId,
                Rating = 5,
                Text = "Вчасно і без пошкоджень.",
                CreatedAt = Seed.Instant,
            });

            await context.SaveChangesAsync(cancellationToken);

            deliveryId = delivery.Id;
        }

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Delete, Route(subject.UserId), admin, body: null, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

            Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        }

        Assert.Equal(0L, await AdministrationApi.CountAsync(
            factory, "asp_net_users", $"id = {subject.UserId}", cancellationToken));
        Assert.Equal(0L, await AdministrationApi.CountAsync(
            factory, "clients", $"id = {clientId.Value}", cancellationToken));
        Assert.Equal(0L, await AdministrationApi.CountAsync(
            factory, "reviews", $"client_id = {clientId.Value}", cancellationToken));

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory, "deliveries", $"id = {deliveryId} AND client_id IS NULL", cancellationToken));

        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task The_client_surface_answers_a_non_client_id_as_absent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var adminUserId = await AdministrationApi.AdminUserIdAsync(client, cancellationToken);
        var dispatcher = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);

        foreach (var id in new[] { adminUserId, dispatcher.UserId, 999_999 })
        {
            using var read = await AdministrationApi.SendAsync(
                client, HttpMethod.Get, Route(id), admin, body: null, cancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
            await AdministrationApi.AssertFailureAsync(read, ErrorCode.COMMON_NOT_FOUND, cancellationToken);

            using var delete = await AdministrationApi.SendAsync(
                client, HttpMethod.Delete, Route(id), admin, body: null, cancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        }

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory, "asp_net_users", $"id = {adminUserId}", cancellationToken));
    }

    [Fact]
    public async Task The_unpaged_roster_for_the_delivery_picker_carries_every_client_against_postgres()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var first = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена", phoneNumber: "+380441234567");
        var second = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Марія", phoneNumber: "+380509876543");

        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var dispatcher = new DispatcherCaller();

        var roster = new ClientAdministrationService(
            services.GetRequiredService<IUnitOfWorkFactory>(),
            new AccessGuard(dispatcher),
            services.GetRequiredService<IValidator<ClientAccountState>>(),
            services.GetRequiredService<IValidator<ListClientsQuery>>());

        var rows = await roster.ListAllAsync(cancellationToken);

        var one = Assert.Single(rows, row => row.UserId == new UserId(first.UserId));
        var two = Assert.Single(rows, row => row.UserId == new UserId(second.UserId));

        Assert.Equal(first.Email, one.Email);
        Assert.Equal("Олена", one.FirstName);
        Assert.Equal("+380441234567", one.PhoneNumber);
        Assert.Equal("+380509876543", two.PhoneNumber);

        foreach (var (row, userId) in new[] { (one, first.UserId), (two, second.UserId) })
        {
            Assert.Equal(
                1L,
                await AdministrationApi.CountAsync(
                    factory,
                    "clients",
                    $"user_id = {userId} AND id = {row.ClientId.Value.ToString(CultureInfo.InvariantCulture)}",
                    cancellationToken));
        }
    }

    private static string Route(int userId) =>
        "/api/clients/" + userId.ToString(CultureInfo.InvariantCulture);

    private sealed class DispatcherCaller : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(int.MaxValue);

        public UserRole Role => UserRole.Dispatcher;

        public DriverId? DriverId => null;

        public ClientId? ClientId => null;
    }

    // Hand-written JSON: the serializer skips nulls, so an anonymous object cannot send a present null.
    private static async Task<HttpResponseMessage> SendRawAsync(
        HttpClient client,
        string path,
        string token,
        string json,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };

        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task<JsonElement> GetAsync(
        HttpClient client,
        string token,
        int userId,
        CancellationToken cancellationToken)
    {
        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, Route(userId), token, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await AdministrationApi.ReadAsync(response, cancellationToken)).GetProperty("data");
    }

    private static JsonElement Row(JsonElement rows, int userId)
    {
        foreach (var row in rows.EnumerateArray())
        {
            if (row.GetProperty("userId").GetInt32() == userId)
            {
                return row;
            }
        }

        Assert.Fail("The roster carried no row for user " + userId.ToString(CultureInfo.InvariantCulture) + ".");

        return default;
    }
}
