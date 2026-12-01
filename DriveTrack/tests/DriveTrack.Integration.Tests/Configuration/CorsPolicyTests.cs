using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace DriveTrack.Integration.Tests.Configuration;

public class CorsPolicyTests(PostgresFixture postgres)
{
    // Valid but unreachable, so a legal case fails at the migrator instead of migrating a local PostgreSQL.
    private const string UnreachableHost = "127.0.0.1";

    private const string UnreachablePort = "1";

    private const string UnreachableConnectionString =
        $"Host={UnreachableHost};Port={UnreachablePort};Database=drivetrack;"
            + "Username=drivetrack;Password=irrelevant;Timeout=1";

    private const string UnreachableEndpoint = $"{UnreachableHost}:{UnreachablePort}";

    private const string OriginKey = "Cors:AllowedOrigins:0";

    private const string EnvironmentOriginKey = "Cors__AllowedOrigins__0";

    [Fact]
    public async Task A_preflight_from_an_allowed_origin_is_answered_with_that_origin_and_credentials()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var request = Preflight(TestConfiguration.AllowedOrigin);
        using var response = await client.SendAsync(request, cancellationToken);

        Assert.True(
            response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins),
            "The preflight came back without an Access-Control-Allow-Origin header.");
        Assert.Equal(TestConfiguration.AllowedOrigin, Assert.Single(origins));

        Assert.True(
            response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var credentials),
            "The preflight came back without an Access-Control-Allow-Credentials header.");
        Assert.Equal("true", Assert.Single(credentials));
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("HTTPS://APP.DRIVETRACK.TEST")]
    [InlineData(TestConfiguration.AllowedOrigin + ":443")]
    public async Task A_preflight_from_a_disallowed_origin_is_answered_without_the_header(string origin)
    {
        // CORS refuses by omitting the header, so a status assertion would pass against AllowAnyOrigin().
        // The last two cases show the middleware compares origins ordinally.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var request = Preflight(origin);
        using var response = await client.SendAsync(request, cancellationToken);

        Assert.False(response.Headers.TryGetValues("Access-Control-Allow-Origin", out _));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://*.example.com")]
    public void A_wildcard_origin_refuses_to_start_naming_the_value_and_the_key(string origin)
    {
        // Pinned here: a subdomain wildcard needs SetIsOriginAllowedToAllowWildcardSubdomains, which this
        // policy never calls, so it would otherwise silently match nothing.
        var refusal = Refusal(origin);

        Assert.Contains("is a wildcard", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(origin, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(OriginKey, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(EnvironmentOriginKey, refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_wildcard_at_a_later_index_refuses_to_start_naming_that_index(int index)
    {
        // A wildcard past the first entry must still be refused, and named by its own key (index 2, with a gap at 1).
        var refusal = Refusal(new Dictionary<int, string?>
        {
            [0] = TestConfiguration.AllowedOrigin,
            [index] = "*",
        });

        Assert.Contains($"Cors:AllowedOrigins:{index}", refusal.Message, StringComparison.Ordinal);
        Assert.Contains($"Cors__AllowedOrigins__{index}", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("app.example.com")]
    [InlineData("/relative")]
    [InlineData("ftp://app.example.com")]
    [InlineData("https://app.example.com/")]
    [InlineData("https://app.example.com/app")]
    [InlineData("https://app.example.com:443")]
    [InlineData("HTTPS://App.Example.com")]
    [InlineData(" https://app.example.com ")]
    [InlineData("https://user:pass@app.example.com")]
    [InlineData("https://@app.example.com")]
    public void A_value_that_is_not_the_origin_a_browser_sends_refuses_to_start_naming_it(string origin)
    {
        // The last five parse but are refused: WithOrigins compares character for character, while Uri
        // normalizes, so each would be accepted and then match nobody.
        var refusal = Refusal(origin);

        Assert.Contains("not the origin a browser would send", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(origin, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(OriginKey, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(EnvironmentOriginKey, refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_origin_refuses_to_start_naming_the_key(string origin)
    {
        // compose.dev.yaml always forwards Cors__AllowedOrigins__0, so an unset variable arrives as a blank entry.
        var refusal = Refusal(origin);

        Assert.Contains(OriginKey, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(EnvironmentOriginKey, refusal.Message, StringComparison.Ordinal);

        Assert.Contains("remove that line from .env", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://app.example.com")]
    public void An_absent_or_explicit_origin_list_is_not_refused(string? origin)
    {
        AssertStoppedAtTheDatabase(StartupFailure(origin));
    }

    [Fact]
    public void The_origin_env_example_ships_is_one_the_check_accepts()
    {
        // The .env.example line every compose stack starts from; nothing else here would notice it breaking.
        AssertStoppedAtTheDatabase(StartupFailure(ComposeStack.EnvExample(EnvironmentOriginKey)));

        Assert.Contains(
            EnvironmentOriginKey,
            ComposeStack.Dev.EnvironmentKeysOf("app"),
            StringComparer.Ordinal);
    }

    private static HttpRequestMessage Preflight(string origin)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Options,
            new Uri("/api/deliveries", UriKind.Relative));

        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");

        return request;
    }

    // Walks the exception chain: WebApplicationFactory surfaces the entry point's failure wrapped.
    private static InvalidOperationException Refusal(string? origin) =>
        Refusal(new Dictionary<int, string?> { [0] = origin });

    private static InvalidOperationException Refusal(IReadOnlyDictionary<int, string?> origins)
    {
        var failure = StartupFailure(origins);

        Assert.NotNull(failure);

        var refusal = Chain(failure)
            .OfType<InvalidOperationException>()
            .FirstOrDefault(exception =>
                exception.Message.Contains("Cors:AllowedOrigins", StringComparison.Ordinal));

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

    private static Exception? StartupFailure(string? origin) =>
        StartupFailure(new Dictionary<int, string?> { [0] = origin });

    // A null value removes that index, so an absent entry differs from a blank one.
    private static Exception? StartupFailure(IReadOnlyDictionary<int, string?> origins)
    {
        var settings = TestConfiguration.Defaults();
        settings["ConnectionStrings:Default"] = UnreachableConnectionString;

        foreach (var (index, origin) in origins)
        {
            var key = $"Cors:AllowedOrigins:{index}";

            if (origin is null)
            {
                settings.Remove(key);
            }
            else
            {
                settings[key] = origin;
            }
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
