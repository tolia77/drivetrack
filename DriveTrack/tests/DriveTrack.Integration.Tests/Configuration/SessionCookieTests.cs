using System.Net;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;
using Npgsql;

namespace DriveTrack.Integration.Tests.Configuration;

public class SessionCookieTests(PostgresFixture postgres)
{
    // Valid but unreachable, so a case past the check stops at the migrator instead of migrating a local PostgreSQL.
    private const string UnreachableHost = "127.0.0.1";

    private const string UnreachablePort = "1";

    private const string UnreachableConnectionString =
        $"Host={UnreachableHost};Port={UnreachablePort};Database=drivetrack;"
            + "Username=drivetrack;Password=irrelevant;Timeout=1";

    private const string UnreachableEndpoint = $"{UnreachableHost}:{UnreachablePort}";

    private const string PolicyKey = "Session:CookieSecurePolicy";

    private const string EnvironmentPolicyKey = "Session__CookieSecurePolicy";

    private const string KeysPathKey = "DataProtection:KeysPath";

    // Expiry is measured from the POST, not from before a host boot of unknown length.
    private DateTimeOffset _postedAt;

    private const string EnvironmentKeysPathKey = "DataProtection__KeysPath";

    private const string SessionCookieName = "drivetrack.session";

    [Fact]
    public async Task With_nothing_configured_the_session_cookie_carries_no_secure_attribute()
    {
        // The default over plain HTTP: no Secure attribute. Defaulting to Always would make browsers drop the cookie.
        var cancellationToken = TestContext.Current.CancellationToken;

        var cookie = await SessionCookieAsync(settings: null, secure: false, cancellationToken);

        Assert.False(
            IsSecure(cookie),
            $"The session cookie carried 'secure' with no '{PolicyKey}' configured: {cookie}");
    }

    [Theory]
    [InlineData("Always")]
    [InlineData("always")]
    public async Task With_Always_configured_the_session_cookie_carries_the_secure_attribute(string configured)
    {
        // Lower-case here too: accepting a value at start-up does not show which policy the parse chose.
        var cancellationToken = TestContext.Current.CancellationToken;

        var cookie = await SessionCookieAsync(Configured(configured), secure: false, cancellationToken);

        Assert.True(
            IsSecure(cookie),
            $"The session cookie carried no 'secure' with '{PolicyKey}' set to '{configured}': {cookie}");
    }

    [Theory]
    [InlineData("SameAsRequest")]
    [InlineData("None")]
    public async Task With_a_policy_that_demands_nothing_the_session_cookie_carries_no_secure_attribute(
        string configured)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var cookie = await SessionCookieAsync(Configured(configured), secure: false, cancellationToken);

        Assert.False(
            IsSecure(cookie),
            $"The session cookie carried 'secure' with '{PolicyKey}' set to '{configured}': {cookie}");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("SameAsRequest", true)]
    [InlineData("None", false)]
    public async Task Over_a_secure_request_SameAsRequest_and_None_part_company(
        string? configured,
        bool expected)
    {
        // Only a secure request tells None from SameAsRequest. The null row shows the absent key
        // still defaults to SameAsRequest.
        var cancellationToken = TestContext.Current.CancellationToken;

        var settings = configured is null ? null : Configured(configured);

        var cookie = await SessionCookieAsync(settings, secure: true, cancellationToken);

        Assert.Equal(expected, IsSecure(cookie));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("SameAsRequest")]
    [InlineData("Always")]
    [InlineData("None")]
    [InlineData("always")]
    [InlineData("ALWAYS")]
    [InlineData("sameasrequest")]
    [InlineData("none")]
    public void A_member_name_in_any_casing_is_not_refused(string? configured)
    {
        // Null is the absent case, which must keep starting.
        AssertStoppedAtTheDatabase(StartupFailure(configured));
    }

    [Theory]
    [InlineData("Maybe")]
    [InlineData("Secure")]
    [InlineData("Always,None")]
    [InlineData(" Always ")]
    public void A_value_that_names_no_policy_refuses_to_start_naming_it(string configured)
    {
        // Enum.TryParse would accept comma-separated combinations and trim padding; both are refused.
        AssertRefusal(Refusal(configured), configured);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    public void A_numeric_value_refuses_to_start_rather_than_meaning_an_ordinal(string configured)
    {
        // Enum.TryParse accepts ordinals, which would select a policy by accident.
        AssertRefusal(Refusal(configured), configured);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_value_refuses_to_start_rather_than_taking_the_default(string configured)
    {
        // Absent takes the default; a blank line is an edit, so it is refused.
        var refusal = Refusal(configured);

        Assert.Contains(PolicyKey, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(EnvironmentPolicyKey, refusal.Message, StringComparison.Ordinal);

        Assert.Contains("remove it entirely", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_policy_env_example_ships_is_one_the_check_accepts()
    {
        // The .env.example line every compose stack starts from; nothing else here would notice it breaking.
        var shipped = ComposeStack.EnvExample(EnvironmentPolicyKey);

        AssertStoppedAtTheDatabase(StartupFailure(shipped));

        // Always would also be accepted, but would break sign-in over the stack's plain HTTP.
        Assert.Equal(nameof(CookieSecurePolicy.SameAsRequest), shipped, StringComparer.Ordinal);

        Assert.Contains(
            EnvironmentPolicyKey,
            ComposeStack.Dev.EnvironmentKeysOf("app"),
            StringComparer.Ordinal);
    }

    [Fact]
    public void Compose_defaults_the_key_rather_than_forwarding_it_bare()
    {
        // Defaulted rather than bare: compose turns an unset bare reference into "", which is refused.
        var forwarded = ComposeStack.Dev.EnvironmentValueOf("app", EnvironmentPolicyKey);

        var prefix = "${" + EnvironmentPolicyKey + ":-";

        Assert.True(
            forwarded.StartsWith(prefix, StringComparison.Ordinal)
                && forwarded.EndsWith('}'),
            $"compose.dev.yaml forwards '{EnvironmentPolicyKey}' as '{forwarded}', which supplies "
                + $"no default. It has to read '{prefix}<value>}}': an .env predating this key leaves "
                + "the variable unset, a bare reference forwards that as the empty string, and a "
                + "blank value is one the app refuses to start on.");

        var defaulted = forwarded[prefix.Length..^1];

        AssertStoppedAtTheDatabase(StartupFailure(defaulted));

        Assert.Equal(nameof(CookieSecurePolicy.SameAsRequest), defaulted, StringComparer.Ordinal);
    }

    [Fact]
    public async Task An_unremembered_sign_in_issues_an_httponly_browser_session_cookie()
    {
        // A browser-session cookie by default, for shared phones; HttpOnly on every shape.
        var cancellationToken = TestContext.Current.CancellationToken;

        var cookie = Parsed(await SessionCookieAsync(settings: null, secure: false, cancellationToken));

        Assert.True(cookie.HttpOnly, "The unremembered session cookie is readable from script.");
        Assert.Null(cookie.Expires);
        Assert.Null(cookie.MaxAge);
    }

    [Fact]
    public async Task A_remembered_sign_in_issues_an_httponly_cookie_that_lives_seven_days()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var cookie = Parsed(await SessionCookieAsync(
            settings: null,
            secure: false,
            cancellationToken,
            rememberMe: true));

        Assert.True(cookie.HttpOnly, "The remembered session cookie is readable from script.");
        AssertSevenDaysFromThePost(cookie);
    }

    [Fact]
    public async Task Registration_signs_in_persistently_and_httponly()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var cookie = Parsed(await RegisteredSessionCookieAsync(cancellationToken));

        Assert.True(cookie.HttpOnly, "The session cookie registration issued is readable from script.");
        AssertSevenDaysFromThePost(cookie);
    }

    [Fact]
    public async Task A_configured_keys_path_receives_the_key_ring_by_the_first_request()
    {
        // The key ring must live in the volume-backed directory to survive a container recreate.
        var cancellationToken = TestContext.Current.CancellationToken;

        var keys = Directory.CreateTempSubdirectory("drivetrack-keys-");

        try
        {
            await SessionCookieAsync(
                new Dictionary<string, string?>(StringComparer.Ordinal) { [KeysPathKey] = keys.FullName },
                secure: false,
                cancellationToken);

            Assert.NotEmpty(keys.GetFiles("key-*.xml"));
        }
        finally
        {
            keys.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task The_sign_in_page_renders_an_unticked_remember_me_checkbox()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            useProbeAuthentication: false);

        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(new Uri("/sign-in", UriKind.Relative), cancellationToken);

        var input = RememberMeInput(html);

        Assert.Contains("type=\"checkbox\"", input, StringComparison.Ordinal);
        Assert.Equal("Form.RememberMe", AttributeOf(input, "name"));

        Assert.DoesNotContain("checked", input, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_cookie_survives_a_restart_onto_the_same_key_directory()
    {
        // A container recreate in miniature: host B on the same key directory must read host A's cookie.
        var cancellationToken = TestContext.Current.CancellationToken;

        var keys = Directory.CreateTempSubdirectory("drivetrack-keys-");
        var elsewhere = Directory.CreateTempSubdirectory("drivetrack-keys-");

        try
        {
            var cookie = await SessionCookieAsync(KeysAt(keys), secure: false, cancellationToken, rememberMe: true);
            var pair = cookie.Split(';')[0];

            using (var same = await ProfileAsync(KeysAt(keys), pair, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, same.StatusCode);
            }

            // Negative control: a host on an empty key directory cannot decrypt the cookie.
            using var other = await ProfileAsync(KeysAt(elsewhere), pair, cancellationToken);

            Assert.Equal(HttpStatusCode.Redirect, other.StatusCode);
            Assert.Contains(
                "/sign-in",
                other.Headers.Location?.OriginalString ?? string.Empty,
                StringComparison.Ordinal);
        }
        finally
        {
            keys.Delete(recursive: true);
            elsewhere.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_configured_keys_path_is_not_refused()
    {
        AssertStoppedAtTheDatabase(StartupFailure(KeysPathKey, Path.GetTempPath()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_keys_path_refuses_to_start_naming_the_key(string configured)
    {
        var failure = StartupFailure(KeysPathKey, configured);

        Assert.NotNull(failure);

        var refusal = Chain(failure)
            .OfType<InvalidOperationException>()
            .FirstOrDefault(exception => exception.Message.Contains(KeysPathKey, StringComparison.Ordinal));

        Assert.NotNull(refusal);
        Assert.Contains(EnvironmentKeysPathKey, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("compose.dev.yaml", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_pins_the_keys_path_to_a_volume_mount()
    {
        // A pinned path only helps with a named volume mounted behind it.
        var pinned = ComposeStack.Dev.EnvironmentValueOf("app", EnvironmentKeysPathKey);

        Assert.Equal(pinned, ComposeStack.Dev.VolumeTargetOf("app", "keys"));
    }

    private static Dictionary<string, string?> KeysAt(DirectoryInfo keys) =>
        new(StringComparer.Ordinal) { [KeysPathKey] = keys.FullName };

    private async Task<HttpResponseMessage> ProfileAsync(
        IReadOnlyDictionary<string, string?> settings,
        string cookie,
        CancellationToken cancellationToken)
    {
        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            useProbeAuthentication: false,
            settings: settings);

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/profile", UriKind.Relative));
        request.Headers.Add("Cookie", cookie);

        var response = await client.SendAsync(request, cancellationToken);

        // Buffered before the host goes away, so the caller reads a finished response.
        await response.Content.LoadIntoBufferAsync(cancellationToken);

        return response;
    }

    // The header carries whole seconds, so the bounds are a minute either side.
    private void AssertSevenDaysFromThePost(SetCookieHeaderValue cookie)
    {
        Assert.NotNull(cookie.Expires);

        var lifetime = cookie.Expires.Value - _postedAt;

        Assert.InRange(
            lifetime,
            TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1),
            TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
    }

    private static string RememberMeInput(string html)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            html,
            "<input[^>]*id=\"sign-in-remember\"[^>]*>",
            System.Text.RegularExpressions.RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, "The sign-in page rendered no input with id 'sign-in-remember'.");

        return match.Value;
    }

    private static string AttributeOf(string element, string attribute)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            element,
            $"\\s{attribute}=\"([^\"]*)\"",
            System.Text.RegularExpressions.RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, $"The element carries no '{attribute}' attribute: {element}");

        return match.Groups[1].Value;
    }

    private static Dictionary<string, string?> Configured(string policy) =>
        new(StringComparer.Ordinal) { [PolicyKey] = policy };

    // Through the real form, the only production path that writes this header. secure drives the host
    // over https://, the only way to tell SameAsRequest from None.
    private Task<string> SessionCookieAsync(
        IReadOnlyDictionary<string, string?>? settings,
        bool secure,
        CancellationToken cancellationToken,
        bool rememberMe = false)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Form.Email"] = TestConfiguration.AdminEmail,
            ["Form.Password"] = TestConfiguration.AdminPassword,
            ["_handler"] = "signIn",
        };

        return SessionCookieFromFormAsync(
            "/sign-in",
            fields,
            settings,
            secure,
            cancellationToken,
            rememberMe ? html => TickRememberMe(html, fields) : null);
    }

    private static void TickRememberMe(string html, Dictionary<string, string> fields)
    {
        var input = RememberMeInput(html);

        fields[AttributeOf(input, "name")] = AttributeOf(input, "value");
    }

    private Task<string> RegisteredSessionCookieAsync(CancellationToken cancellationToken) =>
        SessionCookieFromFormAsync(
            "/register",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Form.FirstName"] = "Олена",
                ["Form.LastName"] = "Коваль",
                ["Form.Email"] = $"remember-{Guid.NewGuid():N}@example.com",
                ["Form.PhoneNumber"] = "+380441234567",
                ["Form.Password"] = "Passw0rd-Test",
                ["Form.PasswordConfirmation"] = "Passw0rd-Test",
                ["_handler"] = "register",
            },
            settings: null,
            secure: false,
            cancellationToken);

    private async Task<string> SessionCookieFromFormAsync(
        string path,
        Dictionary<string, string> fields,
        IReadOnlyDictionary<string, string?>? settings,
        bool secure,
        CancellationToken cancellationToken,
        Action<string>? fromPage = null)
    {
        // useProbeAuthentication: false, so the production cookie scheme is the one under test.
        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            useProbeAuthentication: false,
            settings: settings);

        // No redirects and no cookie container, so the header is read exactly as written. TestServer takes
        // the scheme from the request URI, so https here is what Request.IsHttps reads.
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
            BaseAddress = new Uri(secure ? "https://localhost" : "http://localhost"),
        });

        using var page = await client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        var html = await page.Content.ReadAsStringAsync(cancellationToken);

        var antiforgery = page.Headers.TryGetValues("Set-Cookie", out var issued)
            ? string.Join("; ", issued.Select(value => value.Split(';')[0]))
            : string.Empty;

        fields["__RequestVerificationToken"] = AntiforgeryToken(html);

        fromPage?.Invoke(html);

        using var form = new FormUrlEncodedContent(fields);

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = form,
        };

        if (antiforgery.Length > 0)
        {
            request.Headers.Add("Cookie", antiforgery);
        }

        _postedAt = DateTimeOffset.UtcNow;

        using var response = await client.SendAsync(request, cancellationToken);

        var session = response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.FirstOrDefault(value =>
                value.StartsWith(SessionCookieName + "=", StringComparison.Ordinal))
            : null;

        // A refused sign-in re-renders the form at 200, so only the body names the cause.
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.True(
            session is not null,
            $"The {path} form issued no session cookie, so its attributes cannot be read. "
                + $"Response: {(int)response.StatusCode}, Location: "
                + $"{response.Headers.Location?.OriginalString ?? "(none)"}, body: {body}");

        return session;
    }

    private static SetCookieHeaderValue Parsed(string setCookie)
    {
        Assert.True(
            SetCookieHeaderValue.TryParse(setCookie, out var parsed),
            $"The session cookie's Set-Cookie value does not parse: {setCookie}");

        return parsed;
    }

    // Split on separators: "secure" can occur inside a base64 cookie value.
    private static bool IsSecure(string setCookie) =>
        setCookie
            .Split(';')
            .Skip(1)
            .Any(attribute => string.Equals(attribute.Trim(), "secure", StringComparison.OrdinalIgnoreCase));

    private static string AntiforgeryToken(string html)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            html,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            System.Text.RegularExpressions.RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, "The sign-in form did not render an antiforgery token.");

        return match.Groups[1].Value;
    }

    private static void AssertRefusal(InvalidOperationException refusal, string configured)
    {
        Assert.Contains($"'{configured}'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(PolicyKey, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(EnvironmentPolicyKey, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(".env.example", refusal.Message, StringComparison.Ordinal);

        foreach (var name in Enum.GetNames<CookieSecurePolicy>())
        {
            Assert.Contains($"'{name}'", refusal.Message, StringComparison.Ordinal);
        }
    }

    // Walks the exception chain: WebApplicationFactory surfaces the entry point's failure wrapped.
    private static InvalidOperationException Refusal(string? configured)
    {
        var failure = StartupFailure(configured);

        Assert.NotNull(failure);

        var refusal = Chain(failure)
            .OfType<InvalidOperationException>()
            .FirstOrDefault(exception => exception.Message.Contains(PolicyKey, StringComparison.Ordinal));

        Assert.NotNull(refusal);

        return refusal;
    }

    // The database failure is positive evidence start-up passed every configuration check.
    private static void AssertStoppedAtTheDatabase(Exception? failure)
    {
        Assert.NotNull(failure);

        Assert.DoesNotContain(
            Chain(failure).OfType<InvalidOperationException>(),
            exception => exception.Message.StartsWith("Configuration value '", StringComparison.Ordinal));

        var database = Assert.Single(Chain(failure).OfType<NpgsqlException>());

        Assert.Contains(UnreachableEndpoint, database.Message, StringComparison.Ordinal);
    }

    private static Exception? StartupFailure(string? configured) => StartupFailure(PolicyKey, configured);

    private static Exception? StartupFailure(string key, string? configured)
    {
        var settings = TestConfiguration.Defaults();
        settings["ConnectionStrings:Default"] = UnreachableConnectionString;

        if (configured is not null)
        {
            settings[key] = configured;
        }

        using var factory = new ConfiguredHost(settings);

        // Resolving anything runs Program.cs's top-level statements, and with them the check.
        return Record.Exception(() => factory.Services);
    }

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        if (exception is null)
        {
            yield break;
        }

        yield return exception;

        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions.SelectMany(Chain))
            {
                yield return inner;
            }

            yield break;
        }

        foreach (var inner in Chain(exception.InnerException))
        {
            yield return inner;
        }
    }

    private sealed class ConfiguredHost(IReadOnlyDictionary<string, string?> settings)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);

            builder.UseContentRoot(RepositoryLayout.ProjectDirectory("DriveTrack.Web"));

            foreach (var setting in settings)
            {
                builder.UseSetting(setting.Key, setting.Value);
            }
        }
    }
}
