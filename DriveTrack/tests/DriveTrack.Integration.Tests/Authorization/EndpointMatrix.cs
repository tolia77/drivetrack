using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Authorization;

/// <summary>
/// Allowed describes this request, not the route. Most rows target a missing id (load, guard, then
/// 404), so an allowed probe never writes; guard-first rows send a body the validator rejects.
/// </summary>
internal static class EndpointMatrix
{
    public static readonly UserRole[] Roles =
        [UserRole.Admin, UserRole.Dispatcher, UserRole.Driver, UserRole.Client];

    private static readonly string Missing =
        AuthorizationWorld.MissingId.ToString(CultureInfo.InvariantCulture);

    public static readonly IReadOnlyList<EndpointRow> Rows =
    [
        Public("POST", "api/auth/register", _ => Json(HttpMethod.Post, "/api/auth/register", new { })),
        Public("POST", "api/auth/sign-in", _ => Json(HttpMethod.Post, "/api/auth/sign-in", new { })),

        Row("GET", "api/users/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Get, "/api/users/" + Missing, null)),
        Row("PATCH", "api/users/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Patch, "/api/users/" + Missing, new { })),
        Row("POST", "api/users/{id:int}/password", [UserRole.Admin],
            _ => Json(HttpMethod.Post, "/api/users/" + Missing + "/password", new { })),
        Row("POST", "api/users/{id:int}/email", [UserRole.Admin],
            _ => Json(HttpMethod.Post, "/api/users/" + Missing + "/email", new { })),

        Row("GET", "api/clients", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/clients", null)),
        Row("GET", "api/clients/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/clients/" + Missing, null)),
        Row("PATCH", "api/clients/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Patch, "/api/clients/" + Missing, new { })),
        Row("DELETE", "api/clients/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Delete, "/api/clients/" + Missing, null)),

        Row("POST", "api/dispatchers", [UserRole.Admin],
            _ => Json(HttpMethod.Post, "/api/dispatchers", new { })),
        Row("GET", "api/dispatchers", [UserRole.Admin],
            _ => Json(HttpMethod.Get, "/api/dispatchers", null)),
        Row("GET", "api/dispatchers/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Get, "/api/dispatchers/" + Missing, null)),
        Row("PATCH", "api/dispatchers/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Patch, "/api/dispatchers/" + Missing, new { })),
        Row("DELETE", "api/dispatchers/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Delete, "/api/dispatchers/" + Missing, null)),

        Row("GET", "api/drivers", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/drivers", null)),
        Row("GET", "api/drivers/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/drivers/" + Missing, null)),
        Row("POST", "api/drivers", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Post, "/api/drivers", new { })),
        Row("PUT", "api/drivers/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Put, "/api/drivers/" + Missing, new { })),
        Row("DELETE", "api/drivers/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Delete, "/api/drivers/" + Missing, null)),

        Row("GET", "api/vehicles", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/vehicles", null)),
        Row("GET", "api/vehicles/unassigned", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/vehicles/unassigned", null)),
        Row("GET", "api/vehicles/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/vehicles/" + Missing, null)),
        Row("POST", "api/vehicles", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Post, "/api/vehicles", new { })),
        Row("PUT", "api/vehicles/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Put, "/api/vehicles/" + Missing, new { })),
        Row("DELETE", "api/vehicles/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Delete, "/api/vehicles/" + Missing, null)),

        Row("GET", "api/notifications", [UserRole.Admin],
            _ => Json(HttpMethod.Get, "/api/notifications", null)),

        Row("GET", "api/deliveries", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/deliveries", null)),

        // RequireScope narrows drivers and clients rather than refusing them.
        Row("GET", "api/deliveries/mine", [.. Roles],
            _ => Json(HttpMethod.Get, "/api/deliveries/mine", null)),

        // No query string, so the validator refuses before the geocoder is asked.
        Row("GET", "api/deliveries/places", [UserRole.Admin, UserRole.Dispatcher, UserRole.Client],
            _ => Json(HttpMethod.Get, "/api/deliveries/places", null)),
        Row("GET", "api/deliveries/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/deliveries/" + Missing, null)),
        Row("POST", "api/deliveries", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Post, "/api/deliveries", new { })),

        // Dispatch composes for somebody else, so DeliveryService refuses it here.
        Row("POST", "api/deliveries/requests", [UserRole.Client],
            _ => Json(HttpMethod.Post, "/api/deliveries/requests", new { })),
        Row("PUT", "api/deliveries/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Put, "/api/deliveries/" + Missing, new { })),
        Row("DELETE", "api/deliveries/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Delete, "/api/deliveries/" + Missing, null)),

        // A null assignment never matches a driver, so at a missing id only dispatch passes.
        Row("POST", "api/deliveries/{id:int}/status", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(
                HttpMethod.Post,
                "/api/deliveries/" + Missing + "/status",
                new { status = "InTransit" })),
        Row("POST", "api/deliveries/{id:int}/timeline", [.. Roles],
            _ => Json(
                HttpMethod.Post,
                "/api/deliveries/" + Missing + "/timeline",
                new { note = "нотатка" })),
        Row("GET", "api/deliveries/{id:int}/timeline", [.. Roles],
            _ => Json(HttpMethod.Get, "/api/deliveries/" + Missing + "/timeline", null)),

        // Multipart: a JSON body would get a framework 415 before the guard runs.
        Row("POST", "api/deliveries/{id:int}/proof", [UserRole.Admin, UserRole.Dispatcher],
            _ => Capture("/api/deliveries/" + Missing + "/proof")),
        Row("GET", "api/deliveries/{id:int}/proof", [.. Roles],
            _ => Json(HttpMethod.Get, "/api/deliveries/" + Missing + "/proof", null)),

        Row("GET", "api/reviews", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/reviews", null)),
        Row("GET", "api/reviews/mine", [UserRole.Client],
            _ => Json(HttpMethod.Get, "/api/reviews/mine", null)),
        Row("POST", "api/reviews", [UserRole.Client],
            _ => Json(
                HttpMethod.Post,
                "/api/reviews",
                new { deliveryId = AuthorizationWorld.MissingId, rating = 5, text = "текст" })),
        Row("PUT", "api/reviews/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Put, "/api/reviews/" + Missing, new { rating = 5, text = "текст" })),
        Row("DELETE", "api/reviews/{id:int}", [UserRole.Admin],
            _ => Json(HttpMethod.Delete, "/api/reviews/" + Missing, null)),

        Row("GET", "api/shifts", [UserRole.Admin, UserRole.Dispatcher, UserRole.Driver],
            _ => Json(HttpMethod.Get, "/api/shifts", null)),
        Row("GET", "api/shifts/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/shifts/" + Missing, null)),
        Row("GET", "api/shifts/on-duty", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Get, "/api/shifts/on-duty", null)),

        Row("POST", "api/shifts", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(
                HttpMethod.Post,
                "/api/shifts",
                new
                {
                    driverId = AuthorizationWorld.MissingId,
                    startedAt = "2026-09-01T08:00:00+00:00",
                    endedAt = (string?)null,
                })),
        Row("POST", "api/shifts/start", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(
                HttpMethod.Post, "/api/shifts/start", new { driverId = AuthorizationWorld.MissingId })),
        Row("POST", "api/shifts/end", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(
                HttpMethod.Post, "/api/shifts/end", new { driverId = AuthorizationWorld.MissingId })),
        Row("PUT", "api/shifts/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(
                HttpMethod.Put,
                "/api/shifts/" + Missing,
                new { startedAt = "2026-09-01T08:00:00+00:00" })),
        Row("DELETE", "api/shifts/{id:int}", [UserRole.Admin, UserRole.Dispatcher],
            _ => Json(HttpMethod.Delete, "/api/shifts/" + Missing, null)),

        Row("GET", "proof-assets/{assetId:int}", [.. Roles],
            _ => Json(HttpMethod.Get, "/proof-assets/" + Missing, null)),
    ];

    public static IReadOnlyDictionary<string, EndpointRow> ByKey { get; } =
        Rows.ToDictionary(row => row.Key, StringComparer.Ordinal);

    public static EndpointRow Resolve(string key) =>
        ByKey.TryGetValue(key, out var row)
            ? row
            : throw new ArgumentOutOfRangeException(nameof(key), key, "No endpoint row carries that key.");

    private static EndpointRow Row(
        string verb,
        string template,
        IReadOnlyList<UserRole> allowed,
        Func<AuthorizationWorld, HttpRequestMessage> request) =>
        new(verb, template, IsPublic: false, allowed.ToHashSet(), request);

    private static EndpointRow Public(
        string verb,
        string template,
        Func<AuthorizationWorld, HttpRequestMessage> request) =>
        new(verb, template, IsPublic: true, EndpointMatrix.Roles.ToHashSet(), request);

    /// <summary>A JSON request, built fresh: an <see cref="HttpContent"/> cannot be sent twice.</summary>
    private static HttpRequestMessage Json(HttpMethod method, string path, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    /// <summary>Never reaches the store: the missing delivery 404s before a key is minted.</summary>
    private static HttpRequestMessage Capture(string path)
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent(AuthorizationWorld.ProofRecipientName, Encoding.UTF8), "RecipientName" },

            // Invariant decimals: the host runs under uk-UA.
            { new StringContent("50.4501", Encoding.UTF8), "Latitude" },
            { new StringContent("30.5234", Encoding.UTF8), "Longitude" },
        };

        content.Add(Part(ProofApi.Png, "image/png"), "Signature", "signature.png");
        content.Add(Part(ProofApi.Jpeg, "image/jpeg"), "Photos", "photo.jpg");

        return new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = content,
        };
    }

    private static ByteArrayContent Part(byte[] bytes, string contentType)
    {
        var part = new ByteArrayContent(bytes);

        part.Headers.ContentType = new MediaTypeHeaderValue(contentType);

        return part;
    }
}

internal sealed record EndpointRow(
    string Verb,
    string Template,
    bool IsPublic,
    IReadOnlySet<UserRole> Allowed,
    Func<AuthorizationWorld, HttpRequestMessage> Request)
{
    public string Key => Verb + " " + Template;

    public IEnumerable<UserRole> Refused =>
        IsPublic ? [] : EndpointMatrix.Roles.Where(role => !Allowed.Contains(role));
}
