using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Support;

internal static class ProofApi
{
    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public static readonly byte[] Jpeg = Encoding.UTF8.GetBytes("не справжній знімок, але байти");

    public static async Task<HttpResponseMessage> CaptureAsync(
        HttpClient client,
        string? token,
        int deliveryId,
        CancellationToken cancellationToken,
        string? recipientName = "Олена Петренко",
        double? latitude = 50.4501,
        double? longitude = 30.5234,
        byte[]? signature = null,
        IReadOnlyList<byte[]>? photos = null,
        string photoContentType = "image/jpeg")
    {
        // Disposed with the request: it owns the part streams, which SendAsync still has to read.
        var content = new MultipartFormDataContent();

        if (recipientName is not null)
        {
            content.Add(new StringContent(recipientName, Encoding.UTF8), "RecipientName");
        }

        if (latitude is { } capturedLatitude)
        {
            content.Add(Number(capturedLatitude), "Latitude");
        }

        if (longitude is { } capturedLongitude)
        {
            content.Add(Number(capturedLongitude), "Longitude");
        }

        if (signature is not null)
        {
            content.Add(File(signature, "image/png"), "Signature", "signature.png");
        }

        foreach (var photo in photos ?? [Jpeg])
        {
            content.Add(File(photo, photoContentType), "Photos", "photo.jpg");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri($"/api/deliveries/{deliveryId}/proof", UriKind.Relative))
        {
            Content = content,
        };

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request, cancellationToken);
    }

    public static async Task CaptureOkAsync(
        HttpClient client,
        string token,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        using var response = await CaptureAsync(
            client,
            token,
            deliveryId,
            cancellationToken,
            signature: Png);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public static Task<HttpResponseMessage> ReadAsync(
        HttpClient client,
        string? token,
        int deliveryId,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            $"/api/deliveries/{deliveryId}/proof",
            token,
            body: null,
            cancellationToken);

    public static async Task<HttpResponseMessage> AssetAsync(
        HttpClient client,
        int assetId,
        CancellationToken cancellationToken,
        string? token = null,
        string? cookie = null)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri($"/proof-assets/{assetId}", UriKind.Relative));

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return await client.SendAsync(request, cancellationToken);
    }

    // Through the sign-in form, the only path that writes Set-Cookie.
    public static async Task<string> CookieAsync(
        ApiFactory factory,
        string email,
        string password,
        CancellationToken cancellationToken)
    {
        using var client = factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = false,
            });

        using var page = await client.GetAsync(new Uri("/sign-in", UriKind.Relative), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        var html = await page.Content.ReadAsStringAsync(cancellationToken);

        var antiforgery = page.Headers.TryGetValues("Set-Cookie", out var issued)
            ? string.Join("; ", issued.Select(value => value.Split(';')[0]))
            : string.Empty;

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Form.Email"] = email,
            ["Form.Password"] = password,
            ["_handler"] = "signIn",
            ["__RequestVerificationToken"] = AntiforgeryToken(html),
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/sign-in", UriKind.Relative))
        {
            Content = form,
        };

        if (antiforgery.Length > 0)
        {
            request.Headers.Add("Cookie", antiforgery);
        }

        using var response = await client.SendAsync(request, cancellationToken);

        var session = response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.FirstOrDefault(value =>
                value.StartsWith("drivetrack.session=", StringComparison.Ordinal))
            : null;

        Assert.True(
            session is not null,
            "The sign-in form issued no session cookie; the asset route's cookie half cannot be "
                + "asserted without one.");

        return session.Split(';')[0];
    }

    // Invariant: under uk-UA the decimal separator is a comma, which the binder misreads.
    private static StringContent Number(double value) =>
        new(value.ToString(CultureInfo.InvariantCulture), Encoding.UTF8);

    private static ByteArrayContent File(byte[] bytes, string contentType)
    {
        var part = new ByteArrayContent(bytes);

        // Set explicitly: the validator judges the declared type.
        part.Headers.ContentType = new MediaTypeHeaderValue(contentType);

        return part;
    }

    private static string AntiforgeryToken(string html)
    {
        var match = Regex.Match(
            html,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, "The sign-in form did not render an antiforgery token.");

        return match.Groups[1].Value;
    }
}
