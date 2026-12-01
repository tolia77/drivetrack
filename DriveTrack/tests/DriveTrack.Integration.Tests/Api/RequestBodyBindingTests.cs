using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Reviews;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Api.Envelope;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DriveTrack.Integration.Tests.Api;

public class RequestBodyBindingTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_filter_is_registered_globally_in_the_running_host()
    {
        // Must be global: an attribute on one controller would leave the others answering 500.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);

        // Forces the host to start, so these are the filters the pipeline is actually using.
        using var client = factory.CreateClient();

        var filters = factory.Services.GetRequiredService<IOptions<MvcOptions>>().Value.Filters;

        Assert.Contains(
            filters,
            filter => filter is TypeFilterAttribute { ImplementationType: var type }
                && type == typeof(RequestBodyBindingFilter));
    }

    [Fact]
    public async Task An_empty_body_is_refused_as_a_validation_failure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await PostJsonAsync(
            client,
            "/api/auth/register",
            token: null,
            json: string.Empty,
            cancellationToken);

        var envelope = await AssertRefusedAsync(response, cancellationToken);

        AssertNamesNoField(envelope);
    }

    [Fact]
    public async Task A_malformed_body_is_refused_as_a_validation_failure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await PostJsonAsync(
            client,
            "/api/auth/register",
            token: null,
            json: """{"email":""",
            cancellationToken);

        var envelope = await AssertRefusedAsync(response, cancellationToken);

        // A truncated payload still carries a JSON path ($.email), so a field is named, and it must be that one.
        var fields = envelope.GetProperty("error").GetProperty("fields");

        Assert.Equal(
            ["email"],
            fields.EnumerateObject().Select(field => field.Name).ToArray());
    }

    [Fact]
    public async Task A_literal_null_body_is_refused_as_a_validation_failure()
    {
        // `null` is valid JSON, so the argument binds successfully to a null value.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await PostJsonAsync(
            client,
            "/api/auth/register",
            token: null,
            json: "null",
            cancellationToken);

        await AssertRefusedAsync(response, cancellationToken);
    }

    [Fact]
    public async Task A_wrong_typed_field_on_an_anonymous_route_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await PostJsonAsync(
            client,
            "/api/auth/register",
            token: null,
            json: """{"email": 7}""",
            cancellationToken);

        await AssertRefusedAsync(response, cancellationToken);
    }

    [Fact]
    public async Task A_wrong_typed_field_names_the_offending_property()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        using var response = await PostJsonAsync(
            client,
            "/api/vehicles",
            token,
            json: """
                {
                  "model": "Рено Мастер",
                  "licensePlate": "AA12345678",
                  "capacityKg": 1200,
                  "mileage": "abc"
                }
                """,
            cancellationToken);

        var envelope = await AssertRefusedAsync(response, cancellationToken);
        var fields = envelope.GetProperty("error").GetProperty("fields");

        Assert.Equal(JsonValueKind.Object, fields.ValueKind);
        Assert.True(
            fields.TryGetProperty("mileage", out var messages),
            "Expected error.fields to key the offending property, got: " + fields);

        Assert.All(
            messages.EnumerateArray(),
            message => Assert.False(string.IsNullOrWhiteSpace(message.GetString())));
    }

    [Fact]
    public async Task A_fractional_value_for_an_integer_field_is_refused()
    {
        // 3.5 for an int fails binding of the whole body; it does not arrive as 0.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        using var response = await PostJsonAsync(
            client,
            "/api/reviews",
            carried.Client.Token,
            json: $$"""{"deliveryId": {{carried.DeliveryId}}, "rating": 3.5, "text": "текст"}""",
            cancellationToken);

        var envelope = await AssertRefusedAsync(response, cancellationToken);
        var fields = envelope.GetProperty("error").GetProperty("fields");

        Assert.True(
            fields.TryGetProperty("rating", out _),
            "Expected error.fields to key the offending property, got: " + fields);
    }

    [Fact]
    public async Task A_wrong_typed_field_beside_a_route_value_names_only_the_body_property()
    {
        // Route value plus body: model state has an `id` key beside `$.note`, the only case where
        // FieldsFrom's `$.` anchoring has a key to reject. The id need not exist; binding fails first.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using var response = await PostJsonAsync(
            client,
            "/api/deliveries/999/status",
            dispatcher,
            json: """{"note": 7}""",
            cancellationToken);

        var envelope = await AssertRefusedAsync(response, cancellationToken);
        var fields = envelope.GetProperty("error").GetProperty("fields");

        Assert.Equal(
            ["note"],
            fields.EnumerateObject().Select(field => field.Name).ToArray());
    }

    [Fact]
    public async Task A_wrong_typed_optional_field_is_refused_but_names_nothing()
    {
        // Known gap: Optional<T> reads through a nested Deserialize whose path restarts at `$`, so no
        // field is named. Pinned so that fixing it turns this red.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var vehicleId = await CreateVehicleAsync(client, token, cancellationToken);

        using var response = await SendJsonAsync(
            client,
            HttpMethod.Put,
            "/api/vehicles/" + vehicleId,
            token,
            json: """{"mileage": "abc"}""",
            cancellationToken);

        var envelope = await AssertRefusedAsync(response, cancellationToken);

        AssertNamesNoField(envelope);
    }

    [Fact]
    public async Task An_explicit_null_for_a_non_nullable_field_is_still_the_converters_refusal()
    {
        // OptionalJsonConverter throws during binding, before this filter, so it answers first and names no field.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var vehicleId = await CreateVehicleAsync(client, token, cancellationToken);

        using var response = await SendJsonAsync(
            client,
            HttpMethod.Put,
            "/api/vehicles/" + vehicleId,
            token,
            json: """{"mileage": null}""",
            cancellationToken);

        var envelope = await AssertRefusedAsync(response, cancellationToken);

        AssertNamesNoField(envelope);
    }

    [Fact]
    public async Task An_anonymous_caller_still_meets_401_before_this_refusal()
    {
        // Authentication runs first: an anonymous unbindable body must get 401, not a 422 revealing the route.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await PostJsonAsync(
            client,
            "/api/vehicles",
            token: null,
            json: """{"model": 7}""",
            cancellationToken);

        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.Unauthorized,
            ErrorCode.AUTH_UNAUTHENTICATED,
            cancellationToken);
    }

    [Fact]
    public async Task An_authenticated_caller_lacking_the_role_meets_this_refusal_before_403()
    {
        // Deliberate: the 422 precedes the guard's 403, since it discloses only the caller's own bytes.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Client, cancellationToken);

        using var response = await PostJsonAsync(
            client,
            "/api/vehicles",
            token,
            json: """{"model": 7}""",
            cancellationToken);

        await AssertRefusedAsync(response, cancellationToken);
    }

    [Fact]
    public async Task An_unsupported_media_type_is_still_refused_as_415()
    {
        // UnsupportedContentTypeFilter must keep answering 415 before the binding filter runs.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri("/api/auth/register", UriKind.Relative))
        {
            Content = new StringContent("plain text", Encoding.UTF8, "text/plain"),
        };

        using var response = await client.SendAsync(request, cancellationToken);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task A_well_formed_body_still_reaches_the_action()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await PostJsonAsync(
            client,
            "/api/auth/register",
            token: null,
            json: RegistrationJson(FleetApi.UniqueEmail()),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var envelope = await FleetApi.ReadAsync(response, cancellationToken);

        Assert.True(envelope.GetProperty("success").GetBoolean());
    }

    // Interpolated rather than a sentinel replaced later, so a renamed sentinel can't fail open.
    private static string RegistrationJson(string email) => $$"""
        {
          "firstName": "Олена",
          "lastName": "Петренко",
          "email": "{{email}}",
          "phoneNumber": "+380441234567",
          "password": "{{FleetApi.Password}}",
          "passwordConfirmation": "{{FleetApi.Password}}"
        }
        """;

    private static async Task<int> CreateVehicleAsync(
        HttpClient client,
        string token,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/vehicles",
            token,
            new
            {
                model = "Рено Мастер",
                licensePlate = FleetApi.UniquePlate(),
                capacityKg = 1200m,
                mileage = 42_000,
                nextMaintenanceDate = "2026-12-01",
            },
            cancellationToken);

        var data = await FleetApi.DataAsync(response, cancellationToken);

        return data.GetProperty("id").GetInt32();
    }

    private static Task<HttpResponseMessage> PostJsonAsync(
        HttpClient client,
        string path,
        string? token,
        string json,
        CancellationToken cancellationToken) =>
        SendJsonAsync(client, HttpMethod.Post, path, token, json, cancellationToken);

    // Built by hand: FleetApi.SendAsync serializes an object and can't send these malformed shapes.
    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? token,
        string json,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task<JsonElement> AssertRefusedAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        using var document = JsonDocument.Parse(body);
        var envelope = document.RootElement.Clone();

        Assert.False(envelope.GetProperty("success").GetBoolean());
        Assert.Equal(JsonValueKind.Null, envelope.GetProperty("data").ValueKind);

        var error = envelope.GetProperty("error");

        Assert.Equal(
            nameof(ErrorCode.COMMON_VALIDATION_FAILED),
            error.GetProperty("code").GetString());

        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));

        foreach (var forbidden in (string[])
                 [
                     "traceId",
                     "\"title\"",
                     "JSON value could not be converted",
                     "Path:",
                     "$.",
                     "Command",
                     "System.",
                     "DriveTrack.",
                 ])
        {
            Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
        }

        return envelope;
    }

    private static void AssertNamesNoField(JsonElement envelope) =>
        Assert.False(
            envelope.GetProperty("error").TryGetProperty("fields", out var fields),
            "Expected no error.fields on a request that carries no JSON path, got: " + fields);
}
