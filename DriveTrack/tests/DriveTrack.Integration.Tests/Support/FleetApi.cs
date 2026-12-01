using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Support;

internal static class FleetApi
{
    public const string Password = "Passw0rd-Test";

    public static Task<ApiFactory> CreateAsync(
        string connectionString,
        CancellationToken cancellationToken,
        Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? configureServices = null,
        TimeProvider? clock = null) =>
        ApiFactory.CreateAsync(
            connectionString,
            cancellationToken,
            useProbeAuthentication: false,
            clock: clock,
            configureServices: configureServices);

    public static string UniqueEmail() => Guid.NewGuid().ToString("N")[..12] + "@drivetrack.test";

    // Fits the 20-character plate column.
    public static string UniquePlate() => "AA" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    // Refuses Driver: that needs a driver row too, so use DriverTokenAsync.
    public static async Task<string> TokenAsync(
        ApiFactory factory,
        HttpClient client,
        UserRole role,
        CancellationToken cancellationToken)
    {
        if (role == UserRole.Driver)
        {
            throw new ArgumentOutOfRangeException(
                nameof(role),
                role,
                "A driver account cannot be created here: it would hold role Driver with no drivers "
                    + "row behind it. Create one through POST /api/drivers - see DriverTokenAsync.");
        }

        if (role == UserRole.Admin)
        {
            return await SignInAsync(
                client,
                TestConfiguration.AdminEmail,
                TestConfiguration.AdminPassword,
                cancellationToken);
        }

        if (role == UserRole.Client)
        {
            var clientEmail = UniqueEmail();

            using (var registration = await client.PostAsJsonAsync(
                       new Uri("/api/auth/register", UriKind.Relative),
                       new
                       {
                           firstName = "Олена",
                           lastName = "Петренко",
                           email = clientEmail,
                           phoneNumber = "+380441234567",
                           password = Password,
                           passwordConfirmation = Password,
                       },
                       cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
            }

            return await SignInAsync(client, clientEmail, Password, cancellationToken);
        }

        var email = UniqueEmail();

        await using (var unitOfWork = await factory.Database.UnitOfWorkFactory
                         .CreateAsync(cancellationToken))
        {
            await unitOfWork.Users.CreateAsync(
                new NewUserAccount("Диспетчер", "Тестовий", email),
                Password,
                role,
                cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
        }

        return await SignInAsync(client, email, Password, cancellationToken);
    }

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
        CancellationToken cancellationToken)
    {
        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(json), "The response carried no body.");

        using var document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }

    public static async Task AssertFailureAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        ErrorCode expectedCode,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);

        var envelope = await ReadAsync(response, cancellationToken);

        Assert.False(envelope.GetProperty("success").GetBoolean());
        Assert.Equal(JsonValueKind.Null, envelope.GetProperty("data").ValueKind);

        var error = envelope.GetProperty("error");

        Assert.Equal(expectedCode.ToString(), error.GetProperty("code").GetString());

        var message = error.GetProperty("message").GetString();

        Assert.False(string.IsNullOrWhiteSpace(message));

        Assert.DoesNotContain("SQLSTATE", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("23505", message, StringComparison.Ordinal);
        Assert.DoesNotContain("ix_", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(expectedCode.ToString(), message, StringComparison.Ordinal);
    }

    public static async Task<JsonElement> DataAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var envelope = await ReadAsync(response, cancellationToken);

        Assert.True(
            envelope.GetProperty("success").GetBoolean(),
            "Expected a success envelope, got: " + envelope.ToString());

        return envelope.GetProperty("data");
    }

    public static async Task<JsonElement> ItemsAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        (await DataAsync(response, cancellationToken)).GetProperty("items");
}
