using System.Globalization;
using System.Net;
using System.Text.Json;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Accounts;

public class DispatcherAdministrationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_admin_creates_a_dispatcher_who_can_then_sign_in_as_one()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var email = AdministrationApi.UniqueEmail();

        int userId;

        using (var response = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/dispatchers",
            admin,
            new
            {
                firstName = "Ігор",
                lastName = "Ковальчук",
                email,
                password = AdministrationApi.Password,
            },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            var account = (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("data");

            userId = account.GetProperty("userId").GetInt32();

            Assert.NotNull(response.Headers.Location);
            Assert.Equal(
                "/api/dispatchers/" + userId.ToString(CultureInfo.InvariantCulture),
                response.Headers.Location.OriginalString);

            Assert.Equal("Ігор", account.GetProperty("firstName").GetString());
            Assert.Equal(email, account.GetProperty("email").GetString());
        }

        using (var session = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/sign-in",
            token: null,
            new { email, password = AdministrationApi.Password },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, session.StatusCode);

            Assert.Equal(
                nameof(UserRole.Dispatcher),
                (await AdministrationApi.ReadAsync(session, cancellationToken))
                    .GetProperty("data").GetProperty("role").GetString());
        }

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory, "asp_net_user_roles", $"user_id = {userId}", cancellationToken));

        Assert.Equal(0L, await AdministrationApi.CountAsync(
            factory, "clients", $"user_id = {userId}", cancellationToken));
        Assert.Equal(0L, await AdministrationApi.CountAsync(
            factory, "drivers", $"user_id = {userId}", cancellationToken));

        Assert.Equal(0L, await AdministrationApi.CountAsync(
            factory,
            "asp_net_users",
            $"id = {userId} AND password_hash LIKE '%{AdministrationApi.Password}%'",
            cancellationToken));
    }

    [Fact]
    public async Task An_email_another_account_already_holds_is_a_conflict_and_creates_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        var taken = await AdministrationApi.RegisterClientAsync(client, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/dispatchers",
            admin,
            new
            {
                firstName = "Ігор",
                lastName = "Ковальчук",
                email = taken.Email,
                password = AdministrationApi.Password,
            },
            cancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await AdministrationApi.AssertFailureAsync(
            response, ErrorCode.AUTH_EMAIL_ALREADY_IN_USE, cancellationToken);

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory,
            "asp_net_users",
            $"normalized_email = '{taken.Email.ToUpperInvariant()}'",
            cancellationToken));
    }

    [Fact]
    public async Task An_edit_that_omits_the_password_leaves_the_existing_one_signing_in()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.CreateDispatcherAsync(
            client, admin, cancellationToken, firstName: "Ігор", lastName: "Ковальчук");

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { firstName = "Богдан" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var account = (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("data");

            Assert.Equal("Богдан", account.GetProperty("firstName").GetString());
            Assert.Equal("Ковальчук", account.GetProperty("lastName").GetString());

            Assert.Equal(subject.Email, account.GetProperty("email").GetString());
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task An_edit_that_carries_a_password_replaces_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);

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
    }

    [Fact]
    public async Task A_weak_password_is_refused_by_the_same_policy_as_at_registration()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.CreateDispatcherAsync(
            client, admin, cancellationToken, firstName: "Ігор");

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { firstName = "Богдан", password = "short" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }

        using var read = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, Route(subject.UserId), admin, body: null, cancellationToken);

        Assert.Equal(
            "Ігор",
            (await AdministrationApi.ReadAsync(read, cancellationToken))
                .GetProperty("data").GetProperty("firstName").GetString());

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task The_dispatcher_surface_answers_every_other_kind_of_user_as_absent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var adminUserId = await AdministrationApi.AdminUserIdAsync(client, cancellationToken);
        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var driverUserId = await CreateDriverAsync(factory, cancellationToken);

        foreach (var id in new[] { adminUserId, subject.UserId, driverUserId, 999_999 })
        {
            using var read = await AdministrationApi.SendAsync(
                client, HttpMethod.Get, Route(id), admin, body: null, cancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
            await AdministrationApi.AssertFailureAsync(read, ErrorCode.COMMON_NOT_FOUND, cancellationToken);

            using var edit = await AdministrationApi.SendAsync(
                client, HttpMethod.Patch, Route(id), admin,
                new { firstName = "Хтось" }, cancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);

            using var delete = await AdministrationApi.SendAsync(
                client, HttpMethod.Delete, Route(id), admin, body: null, cancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        }

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory, "asp_net_users", $"id = {adminUserId}", cancellationToken));
        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory, "asp_net_users", $"id = {driverUserId}", cancellationToken));
        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory, "clients", $"user_id = {subject.UserId}", cancellationToken));
    }

    [Fact]
    public async Task Deleting_a_dispatcher_leaves_the_history_they_touched_unattributed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);

        int entryId;

        await using (var context = await factory.Database.CreateContextAsync(cancellationToken))
        {
            var delivery = await Seed.DeliveryAsync(context, cancellationToken);

            var entry = Seed.NewTimelineEntry(delivery.Id, new UserId(subject.UserId));

            context.TimelineEntries.Add(entry);
            await context.SaveChangesAsync(cancellationToken);

            entryId = entry.Id;
        }

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Delete, Route(subject.UserId), admin, body: null, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        Assert.Equal(0L, await AdministrationApi.CountAsync(
            factory, "asp_net_users", $"id = {subject.UserId}", cancellationToken));

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory,
            "timeline_entries",
            $"id = {entryId} AND actor_user_id IS NULL AND actor_display_name IS NOT NULL",
            cancellationToken));

        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task Nobody_below_an_administrator_reaches_this_surface_at_all()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var dispatcher = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);
        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);

        var dispatcherToken = await AdministrationApi.SignInAsync(
            client, dispatcher.Email, AdministrationApi.Password, cancellationToken);
        var clientToken = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        foreach (var token in new[] { dispatcherToken, clientToken })
        {
            using var list = await AdministrationApi.SendAsync(
                client, HttpMethod.Get, "/api/dispatchers", token, body: null, cancellationToken);

            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
            await AdministrationApi.AssertFailureAsync(list, ErrorCode.AUTH_FORBIDDEN, cancellationToken);

            using var create = await AdministrationApi.SendAsync(
                client, HttpMethod.Post, "/api/dispatchers", token,
                new
                {
                    firstName = "Ігор",
                    lastName = "Ковальчук",
                    email = AdministrationApi.UniqueEmail(),
                    password = AdministrationApi.Password,
                },
                cancellationToken);

            Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

            using var delete = await AdministrationApi.SendAsync(
                client, HttpMethod.Delete, Route(dispatcher.UserId), token, body: null, cancellationToken);

            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        }

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory, "asp_net_users", $"id = {dispatcher.UserId}", cancellationToken));

        using var anonymous = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, "/api/dispatchers", token: null, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        await AdministrationApi.AssertFailureAsync(
            anonymous, ErrorCode.AUTH_UNAUTHENTICATED, cancellationToken);
    }

    [Fact]
    public async Task The_roster_carries_every_dispatcher_and_nobody_else()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var adminUserId = await AdministrationApi.AdminUserIdAsync(client, cancellationToken);
        var first = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);
        var second = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);
        var outsider = await AdministrationApi.RegisterClientAsync(client, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, "/api/dispatchers", admin, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var ids = (await AdministrationApi.ReadAsync(response, cancellationToken))
            .GetProperty("data")
            .GetProperty("items")
            .EnumerateArray()
            .Select(row => row.GetProperty("userId").GetInt32())
            .ToArray();

        Assert.Contains(first.UserId, ids);
        Assert.Contains(second.UserId, ids);

        Assert.DoesNotContain(adminUserId, ids);
        Assert.DoesNotContain(outsider.UserId, ids);
    }

    // Both Identity writes meet at one commit; UpdateNameAsync via UserManager.UpdateAsync would invent a
    // concurrency stamp, match no row and answer 409.
    [Fact]
    public async Task An_edit_that_changes_the_name_and_the_password_together_commits_both()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.CreateDispatcherAsync(
            client, admin, cancellationToken, firstName: "Ігор", lastName: "Ковальчук");

        using (var response = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Patch,
            Route(subject.UserId),
            admin,
            new { firstName = "Богдан", lastName = "Шевченко", password = "New-Passw0rd" },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var read = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, Route(subject.UserId), admin, body: null, cancellationToken))
        {
            var account = (await AdministrationApi.ReadAsync(read, cancellationToken))
                .GetProperty("data");

            Assert.Equal("Богдан", account.GetProperty("firstName").GetString());
            Assert.Equal("Шевченко", account.GetProperty("lastName").GetString());
        }

        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, "New-Passw0rd", cancellationToken));
    }

    [Fact]
    public async Task A_weak_password_at_creation_is_refused_and_opens_no_account()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var email = AdministrationApi.UniqueEmail();

        using (var response = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/dispatchers",
            admin,
            new { firstName = "Ігор", lastName = "Ковальчук", email, password = "short" },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }

        Assert.Equal(0L, await AdministrationApi.CountAsync(
            factory,
            "asp_net_users",
            $"normalized_email = '{email.ToUpperInvariant()}'",
            cancellationToken));
    }

    [Fact]
    public async Task Padding_around_a_submitted_name_is_trimmed_before_it_is_stored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);

        using (var created = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/dispatchers",
            admin,
            new
            {
                firstName = "  Оксана  ",
                lastName = " Мельник ",
                email = AdministrationApi.UniqueEmail(),
                password = AdministrationApi.Password,
            },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            var account = (await AdministrationApi.ReadAsync(created, cancellationToken))
                .GetProperty("data");

            Assert.Equal("Оксана", account.GetProperty("firstName").GetString());
            Assert.Equal("Мельник", account.GetProperty("lastName").GetString());
        }

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { firstName = "  Богдан  ", lastName = " Шевченко " }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var read = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, Route(subject.UserId), admin, body: null, cancellationToken);

        var stored = (await AdministrationApi.ReadAsync(read, cancellationToken)).GetProperty("data");

        Assert.Equal("Богдан", stored.GetProperty("firstName").GetString());
        Assert.Equal("Шевченко", stored.GetProperty("lastName").GetString());
    }

    private static string Route(int userId) =>
        "/api/dispatchers/" + userId.ToString(CultureInfo.InvariantCulture);

    private static async Task<int> CreateDriverAsync(
        ApiFactory factory,
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await factory.Database.UnitOfWorkFactory.CreateAsync(cancellationToken);

        var account = await unitOfWork.Users.CreateAsync(
            new NewUserAccount("Іван", "Мельник", AdministrationApi.UniqueEmail()),
            AdministrationApi.Password,
            UserRole.Driver,
            cancellationToken);

        unitOfWork.Drivers.Add(new Driver
        {
            UserId = account.Id,
            LicenseNumber = Guid.NewGuid().ToString("N")[..10],
        });

        await unitOfWork.CommitAsync(cancellationToken);

        return account.Id.Value;
    }
}
