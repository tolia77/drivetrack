using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Support;

internal static class AdministrationApi
{
    public const string Password = "Passw0rd-Test";

    public static Task<ApiFactory> CreateHostAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        ApiFactory.CreateAsync(connectionString, cancellationToken, useProbeAuthentication: false);

    public static string UniqueEmail() => Guid.NewGuid().ToString("N")[..12] + "@drivetrack.test";

    public static async Task<string> SignInAsync(
        HttpClient client,
        string email,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/auth/sign-in", UriKind.Relative),
            new { email, password },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await ReadAsync(response, cancellationToken))
            .GetProperty("data")
            .GetProperty("accessToken")
            .GetString()!;
    }

    public static async Task<bool> CanSignInAsync(
        HttpClient client,
        string email,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/auth/sign-in", UriKind.Relative),
            new { email, password },
            cancellationToken);

        return response.StatusCode == HttpStatusCode.OK;
    }

    public static Task<string> AdminTokenAsync(HttpClient client, CancellationToken cancellationToken) =>
        SignInAsync(client, TestConfiguration.AdminEmail, TestConfiguration.AdminPassword, cancellationToken);

    public static async Task<int> AdminUserIdAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/auth/sign-in", UriKind.Relative),
            new { email = TestConfiguration.AdminEmail, password = TestConfiguration.AdminPassword },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await ReadAsync(response, cancellationToken))
            .GetProperty("data")
            .GetProperty("userId")
            .GetInt32();
    }

    public static async Task<(int UserId, string Email)> RegisterClientAsync(
        HttpClient client,
        CancellationToken cancellationToken,
        string firstName = "Олена",
        string lastName = "Петренко",
        string phoneNumber = "+380441234567")
    {
        var email = UniqueEmail();

        using var response = await client.PostAsJsonAsync(
            new Uri("/api/auth/register", UriKind.Relative),
            new
            {
                firstName,
                lastName,
                email,
                phoneNumber,
                password = Password,
                passwordConfirmation = Password,
            },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var session = (await ReadAsync(response, cancellationToken)).GetProperty("data");

        return (session.GetProperty("userId").GetInt32(), email);
    }

    public static async Task<(int UserId, string Email)> CreateDispatcherAsync(
        HttpClient client,
        string adminToken,
        CancellationToken cancellationToken,
        string firstName = "Ігор",
        string lastName = "Ковальчук")
    {
        var email = UniqueEmail();

        using var response = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/dispatchers",
            adminToken,
            new { firstName, lastName, email, password = Password },
            cancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var account = (await ReadAsync(response, cancellationToken)).GetProperty("data");

        return (account.GetProperty("userId").GetInt32(), email);
    }

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? token,
        object? body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request, cancellationToken);
    }

    // Buffered as a string so a test can read the same response twice.
    public static async Task<JsonElement> ReadAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        JsonDocument.Parse(await BodyAsync(response, cancellationToken)).RootElement;

    public static Task<string> BodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);

        return response.Content.ReadAsStringAsync(cancellationToken);
    }

    public static async Task AssertFailureAsync(
        HttpResponseMessage response,
        ErrorCode expected,
        CancellationToken cancellationToken)
    {
        var envelope = await ReadAsync(response, cancellationToken);

        Assert.False(envelope.GetProperty("success").GetBoolean());

        var error = envelope.GetProperty("error");

        Assert.Equal(expected.ToString(), error.GetProperty("code").GetString());

        var message = error.GetProperty("message").GetString();

        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.DoesNotContain(expected.ToString(), message, StringComparison.Ordinal);
    }

    public static async Task<long> CountAsync(
        ApiFactory factory,
        string table,
        string predicate,
        CancellationToken cancellationToken)
    {
        var value = await factory.Database.ScalarAsync(
            $"SELECT COUNT(*) FROM {table} WHERE {predicate}",
            cancellationToken);

        return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
