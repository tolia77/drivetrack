using System.Globalization;
using System.Net;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Accounts;

public class SelfServiceAccountTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_client_edits_their_own_name_and_phone_number_in_one_request()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена", lastName: "Петренко");
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Patch,
            Route(subject.UserId),
            token,
            new { firstName = "Оксана", lastName = "Яремчук", phoneNumber = "+380671112233" },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var profile = (await AdministrationApi.ReadAsync(response, cancellationToken)).GetProperty("data");

        Assert.Equal("Оксана", profile.GetProperty("firstName").GetString());
        Assert.Equal("Яремчук", profile.GetProperty("lastName").GetString());
        Assert.Equal("+380671112233", profile.GetProperty("phoneNumber").GetString());

        // Read back: the phone number is set on the tracked row, so the response shows it even if nothing was committed.
        var stored = await GetAsync(client, token, subject.UserId, cancellationToken);

        Assert.Equal("Оксана", stored.GetProperty("firstName").GetString());
        Assert.Equal("+380671112233", stored.GetProperty("phoneNumber").GetString());
    }

    [Fact]
    public async Task A_body_naming_one_field_changes_one_field()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена", lastName: "Петренко",
            phoneNumber: "+380441234567");
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), token,
            new { firstName = "Оксана" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var stored = await GetAsync(client, token, subject.UserId, cancellationToken);

        Assert.Equal("Оксана", stored.GetProperty("firstName").GetString());
        Assert.Equal("Петренко", stored.GetProperty("lastName").GetString());
        Assert.Equal("+380441234567", stored.GetProperty("phoneNumber").GetString());
        Assert.Equal(subject.Email, stored.GetProperty("email").GetString());
    }

    [Fact]
    public async Task A_caller_with_no_client_row_may_not_send_a_phone_number()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var dispatcher = await AdministrationApi.CreateDispatcherAsync(
            client, admin, cancellationToken, firstName: "Ігор");

        var token = await AdministrationApi.SignInAsync(
            client, dispatcher.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(dispatcher.UserId), token,
            new { firstName = "Богдан", phoneNumber = "+380441234567" }, cancellationToken))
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

        var stored = await GetAsync(client, token, dispatcher.UserId, cancellationToken);

        Assert.Equal("Ігор", stored.GetProperty("firstName").GetString());

        Assert.Equal(JsonValueKind.Null, stored.GetProperty("phoneNumber").ValueKind);
    }

    [Fact]
    public async Task A_dispatcher_edits_their_own_name_without_mentioning_a_phone_number()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var dispatcher = await AdministrationApi.CreateDispatcherAsync(client, admin, cancellationToken);

        var token = await AdministrationApi.SignInAsync(
            client, dispatcher.Email, AdministrationApi.Password, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(dispatcher.UserId), token,
            new { firstName = "Богдан" }, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "Богдан",
            (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("data").GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task A_client_clearing_their_own_phone_number_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, phoneNumber: "+380441234567");
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await SendRawAsync(
            client, HttpMethod.Patch, Route(subject.UserId), token,
            """{"phoneNumber":null}""", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

            var fields = (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("error")
                .GetProperty("fields");

            Assert.True(fields.TryGetProperty("phoneNumber", out _));
        }

        Assert.Equal(
            "+380441234567",
            (await GetAsync(client, token, subject.UserId, cancellationToken))
                .GetProperty("phoneNumber").GetString());
    }

    [Fact]
    public async Task One_user_may_not_edit_another_and_is_refused_before_anything_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var caller = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var other = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Марія");

        var token = await AdministrationApi.SignInAsync(
            client, caller.Email, AdministrationApi.Password, cancellationToken);

        foreach (var attempt in new[]
        {
            (Method: HttpMethod.Patch, Path: Route(other.UserId), Body: (object)new { firstName = "Оксана" }),
            (Method: HttpMethod.Post, Path: Route(other.UserId) + "/password",
                Body: (object)new
                {
                    currentPassword = AdministrationApi.Password,
                    newPassword = "New-Passw0rd",
                    newPasswordConfirmation = "New-Passw0rd",
                }),
            (Method: HttpMethod.Post, Path: Route(other.UserId) + "/email",
                Body: (object)new { email = AdministrationApi.UniqueEmail() }),
        })
        {
            using var response = await AdministrationApi.SendAsync(
                client, attempt.Method, attempt.Path, token, attempt.Body, cancellationToken);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            await AdministrationApi.AssertFailureAsync(
                response, ErrorCode.AUTH_FORBIDDEN, cancellationToken);

            var body = await AdministrationApi.BodyAsync(response, cancellationToken);

            Assert.DoesNotContain(other.Email, body, StringComparison.Ordinal);
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, other.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task An_anonymous_caller_is_unauthenticated_rather_than_forbidden()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), token: null,
            new { firstName = "Оксана" }, cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AdministrationApi.AssertFailureAsync(
            response, ErrorCode.AUTH_UNAUTHENTICATED, cancellationToken);
    }

    [Fact]
    public async Task A_user_replaces_their_own_password_and_the_old_one_stops_working()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/password", token,
            new
            {
                currentPassword = AdministrationApi.Password,
                newPassword = "New-Passw0rd",
                newPasswordConfirmation = "New-Passw0rd",
            },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

            Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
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

        var stored = await GetAsync(client, token, subject.UserId, cancellationToken);

        Assert.Equal(subject.Email, stored.GetProperty("email").GetString());
    }

    [Fact]
    public async Task A_wrong_current_password_is_refused_and_leaves_the_stored_hash_alone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/password", token,
            new
            {
                currentPassword = "Wrong-Passw0rd",
                newPassword = "New-Passw0rd",
                newPasswordConfirmation = "New-Passw0rd",
            },
            cancellationToken))
        {
            // 422, not 401: a 401 would reach the session-expiry boundary as an expired session.
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            await AdministrationApi.AssertFailureAsync(
                response, ErrorCode.AUTH_CURRENT_PASSWORD_INCORRECT, cancellationToken);
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, "New-Passw0rd", cancellationToken));
    }

    [Fact]
    public async Task A_confirmation_that_does_not_match_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/password", token,
            new
            {
                currentPassword = AdministrationApi.Password,
                newPassword = "New-Passw0rd",
                newPasswordConfirmation = "Other-Passw0rd",
            },
            cancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        var fields = (await AdministrationApi.ReadAsync(response, cancellationToken))
            .GetProperty("error")
            .GetProperty("fields");

        Assert.True(fields.TryGetProperty("newPasswordConfirmation", out _));

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task A_new_password_below_the_policy_is_refused_and_the_account_still_signs_in()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/password", token,
            new
            {
                currentPassword = AdministrationApi.Password,
                newPassword = "abc",
                newPasswordConfirmation = "abc",
            },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

            var error = (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("error");

            Assert.Equal(
                nameof(ErrorCode.COMMON_VALIDATION_FAILED),
                error.GetProperty("code").GetString());
            Assert.True(error.GetProperty("fields").TryGetProperty("password", out _));
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task A_user_changes_their_own_address_and_signs_in_with_the_new_one()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        var replacement = AdministrationApi.UniqueEmail();

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/email", token,
            new { email = replacement }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(
                replacement,
                (await AdministrationApi.ReadAsync(response, cancellationToken))
                    .GetProperty("data").GetProperty("email").GetString());
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, replacement, AdministrationApi.Password, cancellationToken));
        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));

        // The normalized user name matters: user_name_index is the only unique index, the race backstop for emails.
        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory,
            "asp_net_users",
            $"id = {subject.UserId} AND user_name = '{replacement}'",
            cancellationToken));
        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory,
            "asp_net_users",
            $"id = {subject.UserId} AND normalized_user_name = '{replacement.ToUpperInvariant()}'",
            cancellationToken));

        Assert.Equal(
            replacement,
            (await GetAsync(client, token, subject.UserId, cancellationToken))
                .GetProperty("email").GetString());
    }

    [Fact]
    public async Task The_address_a_change_vacated_can_be_claimed_by_a_new_account()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/email", token,
            new { email = AdministrationApi.UniqueEmail() }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var registration = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/auth/register",
            token: null,
            new
            {
                firstName = "Марія",
                lastName = "Коваль",
                email = subject.Email,
                phoneNumber = "+380509876543",
                password = AdministrationApi.Password,
                passwordConfirmation = AdministrationApi.Password,
            },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        var opened = (await AdministrationApi.ReadAsync(registration, cancellationToken))
            .GetProperty("data");

        Assert.NotEqual(subject.UserId, opened.GetProperty("userId").GetInt32());
        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task An_admin_edits_another_user_through_the_same_self_service_routes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);
        var subject = await AdministrationApi.CreateDispatcherAsync(
            client, admin, cancellationToken, firstName: "Ігор");

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(subject.UserId), admin,
            new { firstName = "Богдан" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(
                "Богдан",
                (await AdministrationApi.ReadAsync(response, cancellationToken))
                    .GetProperty("data").GetProperty("firstName").GetString());
        }

        var replacement = AdministrationApi.UniqueEmail();

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/email", admin,
            new { email = replacement }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(
                replacement,
                (await AdministrationApi.ReadAsync(response, cancellationToken))
                    .GetProperty("data").GetProperty("email").GetString());
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, replacement, AdministrationApi.Password, cancellationToken));
        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task An_address_another_account_holds_is_refused_in_any_casing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var other = await AdministrationApi.RegisterClientAsync(client, cancellationToken);

        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/email", token,
            new { email = other.Email.ToUpperInvariant() }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await AdministrationApi.AssertFailureAsync(
                response, ErrorCode.AUTH_EMAIL_ALREADY_IN_USE, cancellationToken);
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
        Assert.True(await AdministrationApi.CanSignInAsync(
            client, other.Email, AdministrationApi.Password, cancellationToken));
    }

    // EmailExistsAsync is true for the caller's own address, so the unchanged case must be checked first.
    [Fact]
    public async Task Sending_the_address_the_account_already_holds_is_not_a_conflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/email", token,
            new { email = subject.Email.ToUpperInvariant() }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            Assert.Equal(
                subject.Email,
                (await AdministrationApi.ReadAsync(response, cancellationToken))
                    .GetProperty("data").GetProperty("email").GetString());
        }

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory,
            "asp_net_users",
            $"id = {subject.UserId} AND email = '{subject.Email}'",
            cancellationToken));
    }

    [Fact]
    public async Task An_address_that_is_not_one_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/email", token,
            new { email = "not-an-address" }, cancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        var fields = (await AdministrationApi.ReadAsync(response, cancellationToken))
            .GetProperty("error")
            .GetProperty("fields");

        Assert.True(fields.TryGetProperty("email", out _));

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task An_admin_changes_a_client_address_through_the_edit_they_already_perform()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        var replacement = AdministrationApi.UniqueEmail();

        using (var response = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Patch,
            "/api/clients/" + subject.UserId.ToString(CultureInfo.InvariantCulture),
            admin,
            new { firstName = "Оксана", email = replacement, password = "New-Passw0rd" },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var updated = (await AdministrationApi.ReadAsync(response, cancellationToken))
                .GetProperty("data");

            Assert.Equal(replacement, updated.GetProperty("email").GetString());
            Assert.Equal("Оксана", updated.GetProperty("firstName").GetString());
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, replacement, "New-Passw0rd", cancellationToken));
        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, "New-Passw0rd", cancellationToken));
    }

    [Fact]
    public async Task An_admin_edit_naming_a_taken_address_writes_nothing_at_all()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена");
        var other = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        var route = "/api/clients/" + subject.UserId.ToString(CultureInfo.InvariantCulture);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, route, admin,
            new { firstName = "Оксана", email = other.Email }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await AdministrationApi.AssertFailureAsync(
                response, ErrorCode.AUTH_EMAIL_ALREADY_IN_USE, cancellationToken);
        }

        using var read = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, route, admin, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var stored = (await AdministrationApi.ReadAsync(read, cancellationToken)).GetProperty("data");

        Assert.Equal("Олена", stored.GetProperty("firstName").GetString());
        Assert.Equal(subject.Email, stored.GetProperty("email").GetString());
    }

    // SetPasswordAsync nulls the hash before the email conflict is raised; a commit in that window would
    // leave the account with no password.
    [Fact]
    public async Task An_admin_edit_refused_after_the_password_was_staged_leaves_the_old_one_working()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(
            client, cancellationToken, firstName: "Олена");
        var other = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        var route = "/api/clients/" + subject.UserId.ToString(CultureInfo.InvariantCulture);

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, route, admin,
            new { firstName = "Оксана", password = "New-Passw0rd", email = other.Email },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await AdministrationApi.AssertFailureAsync(
                response, ErrorCode.AUTH_EMAIL_ALREADY_IN_USE, cancellationToken);
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken));
        Assert.False(await AdministrationApi.CanSignInAsync(
            client, subject.Email, "New-Passw0rd", cancellationToken));

        Assert.Equal(1L, await AdministrationApi.CountAsync(
            factory,
            "asp_net_users",
            $"id = {subject.UserId} AND password_hash IS NOT NULL",
            cancellationToken));

        using var read = await AdministrationApi.SendAsync(
            client, HttpMethod.Get, route, admin, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var stored = (await AdministrationApi.ReadAsync(read, cancellationToken)).GetProperty("data");

        Assert.Equal("Олена", stored.GetProperty("firstName").GetString());
        Assert.Equal(subject.Email, stored.GetProperty("email").GetString());
    }

    [Fact]
    public async Task An_id_no_account_holds_is_a_404_on_every_one_of_the_three_routes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await AdministrationApi.AdminTokenAsync(client, cancellationToken);

        const int Absent = 987654;

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Patch, Route(Absent), admin,
            new { firstName = "Олена" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            await AdministrationApi.AssertFailureAsync(
                response, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(Absent) + "/password", admin,
            new
            {
                currentPassword = AdministrationApi.Password,
                newPassword = AdministrationApi.Password,
                newPasswordConfirmation = AdministrationApi.Password,
            },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            await AdministrationApi.AssertFailureAsync(
                response, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(Absent) + "/email", admin,
            new { email = AdministrationApi.UniqueEmail() }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            await AdministrationApi.AssertFailureAsync(
                response, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }
    }

    [Fact]
    public async Task A_padded_address_is_stored_trimmed_rather_than_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        var replacement = AdministrationApi.UniqueEmail();

        using (var response = await AdministrationApi.SendAsync(
            client, HttpMethod.Post, Route(subject.UserId) + "/email", token,
            new { email = "  " + replacement + "  " }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(
                replacement,
                (await AdministrationApi.ReadAsync(response, cancellationToken))
                    .GetProperty("data").GetProperty("email").GetString());
        }

        Assert.True(await AdministrationApi.CanSignInAsync(
            client, replacement, AdministrationApi.Password, cancellationToken));
    }

    [Fact]
    public async Task A_padded_profile_edit_is_stored_trimmed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await AdministrationApi.CreateHostAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var subject = await AdministrationApi.RegisterClientAsync(client, cancellationToken);
        var token = await AdministrationApi.SignInAsync(
            client, subject.Email, AdministrationApi.Password, cancellationToken);

        using (var response = await AdministrationApi.SendAsync(
            client,
            HttpMethod.Patch,
            Route(subject.UserId),
            token,
            new { firstName = "  Оксана  ", lastName = " Яремчук ", phoneNumber = " +380671112233 " },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var stored = await GetAsync(client, token, subject.UserId, cancellationToken);

        Assert.Equal("Оксана", stored.GetProperty("firstName").GetString());
        Assert.Equal("Яремчук", stored.GetProperty("lastName").GetString());
        Assert.Equal("+380671112233", stored.GetProperty("phoneNumber").GetString());
    }

    private static string Route(int userId) =>
        "/api/users/" + userId.ToString(CultureInfo.InvariantCulture);

    // Hand-written JSON: the serializer skips nulls, so an anonymous object cannot send a present null.
    private static async Task<HttpResponseMessage> SendRawAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string token,
        string json,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative))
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
}
