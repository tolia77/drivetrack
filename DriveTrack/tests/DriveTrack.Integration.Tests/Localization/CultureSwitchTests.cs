using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Components;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Failures;
using DriveTrack.Web.Components.Layout;
using DriveTrack.Web.Components.Shared.DesignSystem;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DriveTrack.Integration.Tests.Localization;

public class CultureSwitchTests(PostgresFixture postgres)
{
    private const string SetCulture = "/set-culture";

    // Statically rendered: with prerendering off, a routed screen's markup isn't in the response.
    private const string StaticPage = "/sign-in";

    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk-UA");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private static readonly Regex TokenInput = new(
        "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
        RegexOptions.None,
        TimeSpan.FromSeconds(5));

    private static readonly Regex HtmlLanguage = new(
        "<html[^>]*\\slang=\"([^\"]*)\"",
        RegexOptions.None,
        TimeSpan.FromSeconds(5));

    [Fact]
    public async Task A_visitor_who_has_chosen_nothing_is_served_Ukrainian_whatever_their_browser_asks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(StaticPage, UriKind.Relative));
        request.Headers.Add("Accept-Language", "en-US,en;q=0.9");

        using var response = await client.SendAsync(request, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var html = await BodyAsync(response, cancellationToken);

        Assert.Equal("uk", LanguageOf(html));
        Assert.Contains(Catalogue("UiText.resx", "SignInTitle"), html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Choosing_English_writes_a_cookie_that_outlives_the_browser_session_and_returns_the_page_in_English()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = Browser(factory);

        using var switched = await SwitchAsync(client, "en-US", StaticPage, cancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        Assert.Equal(StaticPage, switched.Headers.Location?.OriginalString);

        var written = SetCultureCookie(switched);

        Assert.NotNull(written);
        Assert.Contains("en-US", Uri.UnescapeDataString(written), StringComparison.Ordinal);

        // Persistent, not a session cookie; max-age because the endpoint has no clock it may read.
        Assert.Contains("max-age=", written, StringComparison.OrdinalIgnoreCase);

        // The name is declared in two files, so the one actually sent is asserted.
        Assert.StartsWith("drivetrack.culture=", written, StringComparison.Ordinal);

        // Path=/ or it applies to one directory; Lax so cross-site navigation carries it;
        // HttpOnly since no script reads it.
        Assert.Contains("path=/", written, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", written, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", written, StringComparison.OrdinalIgnoreCase);

        // Not Secure over plain HTTP: the browser would discard it on an http:// origin.
        Assert.DoesNotContain("secure", written, StringComparison.OrdinalIgnoreCase);

        using var page = await client.GetAsync(new Uri(StaticPage, UriKind.Relative), cancellationToken);
        var html = await BodyAsync(page, cancellationToken);

        // The lang attribute matters to assistive technology and browser translation.
        Assert.Equal("en", LanguageOf(html));
        Assert.Contains(Catalogue("UiText.en.resx", "SignInTitle"), html, StringComparison.Ordinal);
        Assert.DoesNotContain(Catalogue("UiText.resx", "SignInTitle"), html, StringComparison.Ordinal);

        using var again = await client.GetAsync(new Uri(StaticPage, UriKind.Relative), cancellationToken);

        Assert.Equal("en", LanguageOf(await BodyAsync(again, cancellationToken)));
    }

    [Theory]
    [InlineData("Always", false, true)]
    [InlineData("None", true, false)]
    public async Task The_culture_cookie_follows_the_configured_secure_policy(
        string policy,
        bool secureRequest,
        bool expected)
    {
        // Always must mark the cookie over http://, and None must leave it unmarked over https://.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            settings: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Session:CookieSecurePolicy"] = policy,
            });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri(secureRequest ? "https://localhost" : "http://localhost"),
        });

        using var switched = await SwitchAsync(client, "en-US", StaticPage, cancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);

        var written = SetCultureCookie(switched);

        Assert.NotNull(written);

        // Attribute by attribute, not as a substring: the encoded value could contain "secure".
        var secure = written
            .Split(';')
            .Skip(1)
            .Any(attribute => string.Equals(attribute.Trim(), "secure", StringComparison.OrdinalIgnoreCase));

        Assert.True(
            expected == secure,
            $"With Session:CookieSecurePolicy={policy} over {(secureRequest ? "https" : "http")}, "
                + $"the culture cookie was written as: {written}");
    }

    [Fact]
    public async Task Switching_back_to_Ukrainian_works_the_same_way()
    {
        // uk-UA is also the fallback, so a no-op endpoint would look identical without this.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = Browser(factory);

        using (var toEnglish = await SwitchAsync(client, "en-US", StaticPage, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, toEnglish.StatusCode);
        }

        using (var toUkrainian = await SwitchAsync(client, "uk-UA", StaticPage, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, toUkrainian.StatusCode);
            Assert.Contains("uk-UA", Uri.UnescapeDataString(SetCultureCookie(toUkrainian)!), StringComparison.Ordinal);
        }

        using var page = await client.GetAsync(new Uri(StaticPage, UriKind.Relative), cancellationToken);
        var html = await BodyAsync(page, cancellationToken);

        Assert.Equal("uk", LanguageOf(html));
        Assert.Contains(Catalogue("UiText.resx", "SignInTitle"), html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_culture_nobody_supports_is_refused_without_a_cookie_and_without_a_500()
    {
        // de-DE is a real culture with no catalogue.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = Browser(factory);

        using var response = await SwitchAsync(client, "de-DE", StaticPage, cancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Null(SetCultureCookie(response));

        using var page = await client.GetAsync(new Uri(StaticPage, UriKind.Relative), cancellationToken);

        Assert.Equal("uk", LanguageOf(await BodyAsync(page, cancellationToken)));
    }

    [Fact]
    public async Task A_post_carrying_no_antiforgery_token_is_refused_and_writes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = Browser(factory);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["culture"] = "en-US",
            ["returnUrl"] = StaticPage,
        });

        using var response = await client.PostAsync(new Uri(SetCulture, UriKind.Relative), form, cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(SetCultureCookie(response));
    }

    [Fact]
    public async Task A_post_whose_body_is_not_a_form_is_refused_rather_than_throwing()
    {
        // ReadFormAsync throws without a form content type (a 500); the token goes in the header so the body
        // read is reached.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = Browser(factory);

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(SetCulture, UriKind.Relative))
        {
            Content = new StringContent("{\"culture\":\"en-US\"}", Encoding.UTF8, "application/json"),
        };

        request.Headers.Add("RequestVerificationToken", await TokenAsync(client, cancellationToken));

        using var response = await client.SendAsync(request, cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(SetCultureCookie(response));
    }

    [Fact]
    public async Task A_return_address_that_is_not_local_is_refused_and_the_caller_goes_to_the_root()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = Browser(factory);

        // IsLocalUrl alone doesn't settle the last three: "~/" is app-relative and backslashes can be read as
        // an authority.
        var hostileUrls = new[]
        {
            "https://evil.test",
            "//evil.test/path",
            "https://evil.test/x?y=1",
            "~/deliveries",
            "/\\evil.test",
            "\\\\evil.test",

            // CR/LF would make the Location header writer throw.
            "/deliveries\r\nX-Injected: 1",
        };

        foreach (var hostile in hostileUrls)
        {
            using var response = await SwitchAsync(client, "en-US", hostile, cancellationToken);

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/", response.Headers.Location?.OriginalString);
        }
    }

    [Fact]
    public async Task A_local_return_address_is_honoured_so_the_switch_leaves_the_reader_where_they_were()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = Browser(factory);

        using var response = await SwitchAsync(client, "en-US", "/deliveries?overdue=true", cancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/deliveries?overdue=true", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_error_envelope_speaks_the_language_the_cookie_chose()
    {
        // Compared with catalogue values: rewording mustn't fail this, a missing translation must.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var ukrainian = await EnvelopeAsync(client, culture: null, cancellationToken);
        var english = await EnvelopeAsync(client, "en-US", cancellationToken);

        Assert.Equal(
            Catalogue("ErrorMessages.resx", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
            ukrainian.Message);

        Assert.Equal(
            Catalogue("ErrorMessages.en.resx", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
            english.Message);

        Assert.NotEmpty(english.Fields);

        // Key sets first: indexing by a missing key throws without naming it.
        Assert.Equal(
            ukrainian.Fields.Keys.Order(StringComparer.Ordinal).ToArray(),
            english.Fields.Keys.Order(StringComparer.Ordinal).ToArray());

        foreach (var (field, message) in english.Fields)
        {
            Assert.NotEqual(ukrainian.Fields[field], message);
            Assert.False(
                message.Any(character => character is >= 'Ѐ' and <= 'ӿ'),
                $"The English envelope's field message for '{field}' is still Ukrainian: {message}");
        }
    }

    [Fact]
    public async Task A_screen_names_a_refused_field_in_the_reader_s_own_language()
    {
        // FieldNames is read only by DtFailureBanner, so it is invisible over HTTP.
        var failures = new Dictionary<string, object?>
        {
            ["Failures"] = (IReadOnlyList<ScreenFailure>)
            [
                new ScreenFailure("PackageWeightKg", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
            ],
        };

        var ukrainian = await ComponentRenderer.RenderAsync<DtFailureBanner>(failures);
        var english = await ComponentRenderer.RenderAsync<DtFailureBanner>(failures, culture: English);

        Assert.Contains(Catalogue("FieldNames.resx", "PackageWeightKg"), ukrainian, StringComparison.Ordinal);
        Assert.Contains(Catalogue("ErrorMessages.resx", nameof(ErrorCode.COMMON_VALIDATION_FAILED)), ukrainian, StringComparison.Ordinal);

        Assert.Contains(Catalogue("FieldNames.en.resx", "PackageWeightKg"), english, StringComparison.Ordinal);
        Assert.Contains(Catalogue("ErrorMessages.en.resx", nameof(ErrorCode.COMMON_VALIDATION_FAILED)), english, StringComparison.Ordinal);

        var banner = SharedMarkup.TextOf(SharedMarkup.ElementWithClass(ukrainian, "div", "alert-danger"));

        Assert.False(SharedMarkup.HasLatinWord(banner), banner);
        Assert.True(SharedMarkup.IsUkrainian(banner), banner);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(UserRole.Client)]
    public async Task The_navigation_offers_both_languages_and_posts_them_to_the_endpoint_that_records_them(
        UserRole? role)
    {
        // Rendered at a non-root path: at the root, reading and ignoring the current path give the same markup.
        const string path = "/deliveries";

        var html = await ShellCaller.RenderAsync<NavMenu>(role, path: path);

        var form = SharedMarkup.ElementWithClass(html, "nav", "dt-nav");

        Assert.Contains($"action=\"{SetCulture}\"", html, StringComparison.Ordinal);
        Assert.Contains("method=\"post\"", form, StringComparison.Ordinal);

        // Must be a local URL: an absolute NavigationManager.Uri is refused and redirects to the root.
        Assert.Contains(
            $"name=\"returnUrl\" value=\"{path}\"",
            html,
            StringComparison.Ordinal);

        // The token is checked in source: the harness's AntiforgeryStateProvider returns null, so none renders.
        Assert.Contains(
            "<AntiforgeryToken />",
            SharedMarkup.ReadShared("DtLanguageSwitch.razor"),
            StringComparison.Ordinal);
        Assert.Contains(
            "<DtLanguageSwitch ReturnUrl=\"@ReturnUrl\" />",
            SharedMarkup.ReadComponent("Layout", "NavMenu.razor"),
            StringComparison.Ordinal);

        // Spelled exactly as Program.cs matches them; "en" or "uk" would be refused.
        Assert.Contains("name=\"culture\"", html, StringComparison.Ordinal);
        OptionFor("uk-UA", html);
        OptionFor("en-US", html);

        // A DOM attribute, not a Blazor handler: the access-denied page has no circuit.
        Assert.Contains("onchange=\"this.form.submit()\"", html, StringComparison.Ordinal);

        Assert.Contains("class=\"dt-lang__select\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-lang__select--light", html, StringComparison.Ordinal);

        Assert.Contains(Catalogue("UiText.resx", "LanguageUkrainian"), html, StringComparison.Ordinal);
        Assert.Contains(Catalogue("UiText.resx", "LanguageEnglish"), html, StringComparison.Ordinal);

        // The selection is the only part of this control that moves with the culture.
        Assert.Contains("selected", OptionFor("uk-UA", html), StringComparison.Ordinal);
        Assert.DoesNotContain("selected", OptionFor("en-US", html), StringComparison.Ordinal);

        var english = await ShellCaller.RenderAsync<NavMenu>(role, English, path);

        Assert.Contains("selected", OptionFor("en-US", english), StringComparison.Ordinal);
        Assert.DoesNotContain("selected", OptionFor("uk-UA", english), StringComparison.Ordinal);

        Assert.Contains(Catalogue("UiText.resx", "Language"), html, StringComparison.Ordinal);
        Assert.Contains(Catalogue("UiText.en.resx", "Language"), english, StringComparison.Ordinal);
    }

    private static string OptionFor(string culture, string html)
    {
        var match = Regex.Match(
            html,
            "<option[^>]*value=\"" + Regex.Escape(culture) + "\"[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, $"The menu rendered no switcher option for {culture}.");

        return match.Value;
    }

    [Fact]
    public void Each_culture_formats_a_date_and_a_number_its_own_way()
    {
        // Known values, not CurrentCulture, so missing ICU data fails rather than passing.
        var date = new DateOnly(2026, 9, 16);

        Assert.Equal("16.09.2026", date.ToString("d", Ukrainian));
        Assert.Equal("9/16/2026", date.ToString("d", English));

        Assert.Equal("1,234.5", 1234.5m.ToString("N1", English));

        // The group separator's exact code point is an ICU detail, so only the parts around it are asserted.
        var grouped = 1234.5m.ToString("N1", Ukrainian);

        Assert.StartsWith("1", grouped, StringComparison.Ordinal);
        Assert.EndsWith("234,5", grouped, StringComparison.Ordinal);
        Assert.DoesNotContain(".", grouped, StringComparison.Ordinal);
    }

    private static HttpClient Browser(ApiFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> SwitchAsync(
        HttpClient client,
        string culture,
        string returnUrl,
        CancellationToken cancellationToken)
    {
        var token = await TokenAsync(client, cancellationToken);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["culture"] = culture,
            ["returnUrl"] = returnUrl,
            ["__RequestVerificationToken"] = token,
        });

        return await client.PostAsync(new Uri(SetCulture, UriKind.Relative), form, cancellationToken);
    }

    private static async Task<string> TokenAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var page = await client.GetAsync(new Uri(StaticPage, UriKind.Relative), cancellationToken);

        var match = TokenInput.Match(await page.Content.ReadAsStringAsync(cancellationToken));

        Assert.True(match.Success, "The statically rendered page carried no antiforgery token.");

        return match.Groups[1].Value;
    }

    private static string? SetCultureCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.FirstOrDefault(value =>
                value.StartsWith(CultureCookie.Name + "=", StringComparison.Ordinal)
                && !value.StartsWith(CultureCookie.Name + "=;", StringComparison.Ordinal))
            : null;

    private static async Task<(string Message, Dictionary<string, string> Fields)> EnvelopeAsync(
        HttpClient client,
        string? culture,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri("/api/probe/validation", UriKind.Relative));

        if (culture is not null)
        {
            request.Headers.Add("Cookie", CultureCookie.Header(culture));
        }

        using var response = await client.SendAsync(request, cancellationToken);
        var envelope = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);

        Assert.NotNull(envelope);

        var error = envelope.RootElement.GetProperty("error");

        var fields = error.GetProperty("fields")
            .EnumerateObject()
            .ToDictionary(
                property => property.Name,
                property => string.Join(" ", property.Value.EnumerateArray().Select(entry => entry.GetString())),
                StringComparer.Ordinal);

        return (error.GetProperty("message").GetString()!, fields);
    }

    private static string Catalogue(string fileName, string key)
    {
        var path = Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
            "Resources",
            fileName);

        var value = XDocument.Load(path)
            .Root!
            .Elements("data")
            .Where(element => string.Equals(element.Attribute("name")?.Value, key, StringComparison.Ordinal))
            .Select(element => element.Element("value")?.Value)
            .FirstOrDefault();

        Assert.True(value is not null, $"{Path.GetFileName(path)} has no entry for {key}.");

        return value!;
    }

    // No widened HtmlEncoder, so Cyrillic is escaped and must be decoded.
    private static async Task<string> BodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken));

    private static string LanguageOf(string html)
    {
        var match = HtmlLanguage.Match(html);

        Assert.True(match.Success, "The response carried no <html lang=\"…\"> attribute.");

        return match.Groups[1].Value;
    }
}
