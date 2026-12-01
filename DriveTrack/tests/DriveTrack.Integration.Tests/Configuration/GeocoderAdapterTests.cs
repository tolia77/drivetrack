using System.Diagnostics;
using System.Globalization;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Geocoding;
using DriveTrack.Integration.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DriveTrack.Integration.Tests.Configuration;

// No database: AddInfrastructure needs a connection string to be present, not reachable.
public class GeocoderAdapterTests : IDisposable
{
    private readonly List<ServiceProvider> _providers = [];

    private readonly RecordingLogger _logs = new();

    private const string ValidConnectionString =
        "Host=localhost;Port=5432;Database=drivetrack;Username=drivetrack;Password=irrelevant";

    private const string UserAgent = "DriveTrack-Tests/1.0";

    // Nominatim's policy is one second; shorter here to keep the suite fast. The gate is the same.
    private const int PacingInterval = 400;

    // A literal rather than nameof: the adapter is internal to Infrastructure.
    private const string GeocoderCategory = "NominatimGeocoder";

    [Fact]
    public async Task A_reverse_lookup_answers_the_display_name_the_provider_returned()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Nominatim sends both name and display_name; reading the wrong key yields a non-address.
        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """{"name":"1","display_name":"Хрещатик, 1, Київ, Україна","lat":"50.45","lon":"30.52"}"""));

        var geocoder = Resolve(server);

        var address = await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken);

        Assert.Equal("Хрещатик, 1, Київ, Україна", address);
    }

    [Fact]
    public async Task A_reverse_lookup_sends_the_coordinates_the_right_way_round_and_names_itself()
    {
        // Swapped coordinates still return an address, just the wrong one, and Nominatim refuses a missing User-Agent.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """{"display_name":"Хрещатик, 1, Київ, Україна"}"""));

        var geocoder = Resolve(server);

        // Under uk-UA, or the invariant assertions would pass on a machine that already writes a dot.
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("uk-UA");

        try
        {
            await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        var request = Assert.Single(server.Requests);

        Assert.StartsWith("/reverse?", request.Target, StringComparison.Ordinal);
        Assert.Contains("format=json", request.Target, StringComparison.Ordinal);

        // uk-UA writes 50,4501, and a comma is a value separator to the geocoder.
        Assert.Contains("lat=50.4501", request.Target, StringComparison.Ordinal);
        Assert.Contains("lon=30.5234", request.Target, StringComparison.Ordinal);

        Assert.Equal(UserAgent, request.UserAgent);
    }

    [Fact]
    public async Task A_refusal_arriving_as_a_success_answers_no_address()
    {
        // Nominatim reports "cannot place that" as a 200 with an error object, so the shape is checked.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """{"error":"Unable to geocode"}"""));

        var geocoder = Resolve(server);

        Assert.Null(await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken));
    }

    [Fact]
    public async Task A_refusal_and_a_body_that_is_not_json_both_answer_no_address()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var refusing = LoopbackHttpServer.Start(
            _ => new LoopbackHttpServer.CannedResponse(429, "rate limited"));

        Assert.Null(await Resolve(refusing).DescribeAsync(50.45, 30.52, cancellationToken));

        await using var babbling = LoopbackHttpServer.Start(
            _ => new LoopbackHttpServer.CannedResponse(200, "<html>not json</html>"));

        Assert.Null(await Resolve(babbling).DescribeAsync(50.45, 30.52, cancellationToken));
        Assert.Empty(await Resolve(babbling).SearchAsync("Хрещатик", cancellationToken));
    }

    [Fact]
    public async Task A_forward_search_reads_coordinates_that_arrive_as_strings()
    {
        // Nominatim writes lat and lon as JSON strings; expecting numbers would silently drop every row.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """
            [
              {"display_name":"Хрещатик, 1, Київ","lat":"50.4472","lon":"30.5222"},
              {"display_name":"Хрещатик, 22, Київ","lat":50.4489,"lon":30.5231}
            ]
            """));

        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("uk-UA");

        IReadOnlyList<GeocodedPlace> places;

        try
        {
            places = await Resolve(server).SearchAsync("Хрещатик", cancellationToken);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        Assert.Equal(2, places.Count);
        Assert.Equal("Хрещатик, 1, Київ", places[0].Address);
        Assert.Equal(50.4472, places[0].Latitude);
        Assert.Equal(30.5222, places[0].Longitude);

        Assert.Equal(50.4489, places[1].Latitude);

        var request = Assert.Single(server.Requests);

        Assert.StartsWith("/search?", request.Target, StringComparison.Ordinal);
        Assert.Contains("q=" + Uri.EscapeDataString("Хрещатик"), request.Target, StringComparison.Ordinal);
        Assert.Equal(UserAgent, request.UserAgent);
    }

    [Fact]
    public async Task A_row_this_system_could_not_use_is_dropped_rather_than_thrown_on()
    {
        // MapLocation throws on out-of-range coordinates, so a third party's malformed row is dropped here.
        // NaN slips past a range check written as comparisons, and double.TryParse accepts "NaN".
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """
            [
              {"display_name":"Поза межами","lat":"500","lon":"30.5"},
              {"display_name":"Не число","lat":"NaN","lon":"NaN"},
              {"display_name":"Без координат"},
              {"lat":"50.45","lon":"30.52"},
              {"display_name":"Хрещатик, 1, Київ","lat":"50.4472","lon":"30.5222"}
            ]
            """));

        var places = await Resolve(server).SearchAsync("Хрещатик", cancellationToken);

        var place = Assert.Single(places);

        Assert.Equal("Хрещатик, 1, Київ", place.Address);
    }

    [Fact]
    public async Task Two_lookups_through_one_adapter_start_at_least_an_interval_apart()
    {
        // Nominatim allows one request per second, and one delivery create queues two lookups. The gate
        // spaces request starts, not durations.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """{"display_name":"Хрещатик, 1, Київ"}"""));

        var geocoder = Resolve(server);

        var elapsed = Stopwatch.StartNew();
        var first = Stopwatch.StartNew();

        await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken);

        first.Stop();

        await geocoder.DescribeAsync(50.4502, 30.5235, cancellationToken);

        elapsed.Stop();

        Assert.Equal(2, server.Requests.Count);

        // A shade under the interval: Stopwatch and the timer wheel are different clocks, and Windows
        // rounds the wheel to about 15ms.
        Assert.True(
            elapsed.ElapsedMilliseconds >= PacingInterval - 50,
            $"The second lookup started after {elapsed.ElapsedMilliseconds}ms, "
                + $"inside the {PacingInterval}ms pacing interval.");

        // The first request must not wait: the assertion above cannot see a gate that waits twice.
        Assert.True(
            first.ElapsedMilliseconds < PacingInterval - 50,
            $"The first lookup, with no request before it to be paced against, took "
                + $"{first.ElapsedMilliseconds}ms - long enough that it waited at the gate.");
    }

    [Fact]
    public async Task A_lookup_whose_interval_has_already_passed_is_not_made_to_wait_again()
    {
        // The gate spaces starts; it is not a token to re-earn, so an idle worker never waits.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """{"display_name":"Хрещатик, 1, Київ"}"""));

        var geocoder = Resolve(server, intervalMilliseconds: 200);

        await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken);

        await Task.Delay(TimeSpan.FromMilliseconds(400), cancellationToken);

        var elapsed = Stopwatch.StartNew();

        await geocoder.DescribeAsync(50.4502, 30.5235, cancellationToken);

        elapsed.Stop();

        Assert.Equal(2, server.Requests.Count);

        Assert.True(
            elapsed.ElapsedMilliseconds < 200,
            $"The second lookup took {elapsed.ElapsedMilliseconds}ms although its interval had "
                + "already passed, so the gate held it anyway.");
    }

    [Fact]
    public async Task Concurrent_lookups_in_both_directions_queue_behind_the_one_gate()
    {
        // Concurrent callers: without the semaphore they would compute the same remainder and hit the wire
        // together. Both directions share one quota, so they share one gate.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(request =>
            request.Target.StartsWith("/search", StringComparison.Ordinal)
                ? new LoopbackHttpServer.CannedResponse(
                    200,
                    """[{"display_name":"Хрещатик, 1, Київ","lat":"50.4472","lon":"30.5222"}]""")
                : new LoopbackHttpServer.CannedResponse(
                    200,
                    """{"display_name":"Хрещатик, 1, Київ"}"""));

        var geocoder = Resolve(server);

        var elapsed = Stopwatch.StartNew();

        Task[] lookups =
        [
            geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken),
            geocoder.SearchAsync("Хрещатик", cancellationToken),
            geocoder.DescribeAsync(50.4502, 30.5235, cancellationToken),
            geocoder.SearchAsync("Володимирська", cancellationToken),
        ];

        await Task.WhenAll(lookups);

        elapsed.Stop();

        Assert.Equal(lookups.Length, server.Requests.Count);

        // Four requests are three intervals apart, whatever order the gate lets them through in.
        var floor = (PacingInterval * (lookups.Length - 1)) - 50;

        Assert.True(
            elapsed.ElapsedMilliseconds >= floor,
            $"Four concurrent lookups took {elapsed.ElapsedMilliseconds}ms, "
                + $"under the {floor}ms three intervals of pacing come to.");
    }

    [Fact]
    public async Task A_zero_interval_paces_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """{"display_name":"Хрещатик, 1, Київ"}"""));

        var geocoder = Resolve(server, intervalMilliseconds: 0);

        var elapsed = Stopwatch.StartNew();

        await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken);
        await geocoder.DescribeAsync(50.4502, 30.5235, cancellationToken);
        await geocoder.DescribeAsync(50.4503, 30.5236, cancellationToken);

        elapsed.Stop();

        Assert.Equal(3, server.Requests.Count);

        Assert.True(
            elapsed.ElapsedMilliseconds < 1000,
            $"Three unpaced loopback lookups took {elapsed.ElapsedMilliseconds}ms, "
                + "which is long enough that something waited.");
    }

    [Fact]
    public async Task A_lookup_cancelled_while_it_waits_for_its_turn_answers_no_address_and_says_so()
    {
        // Callers get one answer for every failure; only the log tells "gate gave up" from "no address".
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """{"display_name":"Хрещатик, 1, Київ"}"""));

        // Long enough that the second lookup is certainly still at the gate when the token trips.
        var geocoder = Resolve(server, intervalMilliseconds: 5000);

        await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken);

        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        giveUp.CancelAfter(TimeSpan.FromMilliseconds(50));

        Assert.Null(await geocoder.DescribeAsync(50.4502, 30.5235, giveUp.Token));

        Assert.Single(server.Requests);

        var warning = Assert.Single(_logs.Messages(LogLevel.Warning, GeocoderCategory));

        Assert.Contains("pacing gate", warning, StringComparison.Ordinal);
        Assert.Contains("reverse lookup", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_turn_that_would_arrive_after_the_lookup_budget_is_given_up_on()
    {
        // The gate wait is bounded by the lookup's own timeout; nothing waits for an address.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            """[{"display_name":"Хрещатик, 1, Київ","lat":"50.4472","lon":"30.5222"}]"""));

        var geocoder = Resolve(server, intervalMilliseconds: 30_000, timeoutSeconds: 1);

        await geocoder.SearchAsync("Хрещатик", cancellationToken);

        var elapsed = Stopwatch.StartNew();

        Assert.Empty(await geocoder.SearchAsync("Володимирська", cancellationToken));

        elapsed.Stop();

        Assert.Single(server.Requests);

        // A small multiple of the one-second budget: at ten seconds a gate that honoured nine of its
        // thirty would pass.
        Assert.True(
            elapsed.ElapsedMilliseconds < 3_000,
            $"The gate held the caller for {elapsed.ElapsedMilliseconds}ms against a 1000ms "
                + "budget, so the wait was bounded by the interval rather than by the deadline.");

        var warning = Assert.Single(_logs.Messages(LogLevel.Warning, GeocoderCategory));

        Assert.Contains("pacing gate", warning, StringComparison.Ordinal);
        Assert.Contains("forward search", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lookup_that_waited_at_the_gate_gets_only_the_rest_of_its_budget_on_the_wire()
    {
        // One deadline covers both the gate and the wire, not one each.
        var cancellationToken = TestContext.Current.CancellationToken;

        using var release = new ManualResetEventSlim(false);

        var served = 0;

        await using var server = LoopbackHttpServer.Start(_ =>
        {
            // The second lookup hangs so its wire call can only end at a deadline; bounded so a
            // failing assertion cannot leave a thread parked.
            if (Interlocked.Increment(ref served) > 1)
            {
                release.Wait(TimeSpan.FromSeconds(10));
            }

            return new LoopbackHttpServer.CannedResponse(
                200,
                """{"display_name":"Хрещатик, 1, Київ","lat":"50.45","lon":"30.52"}""");
        });

        var geocoder = Resolve(server, intervalMilliseconds: 1000, timeoutSeconds: 2);

        Assert.NotNull(await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken));

        var elapsed = Stopwatch.StartNew();

        Assert.Null(await geocoder.DescribeAsync(50.4600, 30.5300, cancellationToken));

        elapsed.Stop();

        release.Set();

        Assert.Equal(2, server.Requests.Count);

        // Two budgets would be 1000ms at the gate plus a fresh 2000ms on the wire; one is 2000ms in all.
        Assert.True(
            elapsed.ElapsedMilliseconds < 2_600,
            $"The second lookup cost {elapsed.ElapsedMilliseconds}ms against a 2000ms timeout, so "
                + "the wait at the gate was not deducted from the wire call's budget.");
    }

    [Theory]
    [InlineData(429)]
    [InlineData(403)]
    [InlineData(503)]
    public async Task A_provider_refusing_the_deployment_records_the_refusal_and_its_status(int status)
    {
        // 429, 403 and 503 are how Nominatim says the pacing is wrong; each must be logged, not just nulled.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(
            _ => new LoopbackHttpServer.CannedResponse(status, "refused"));

        Assert.Null(await Resolve(server).DescribeAsync(50.4501, 30.5234, cancellationToken));

        var warning = Assert.Single(_logs.Messages(LogLevel.Warning, GeocoderCategory));

        Assert.Contains("refused by the provider", warning, StringComparison.Ordinal);
        Assert.Contains(
            status.ToString(CultureInfo.InvariantCulture),
            warning,
            StringComparison.Ordinal);
        Assert.Contains("reverse lookup", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lookup_that_fails_before_an_answer_is_read_says_so_in_the_log()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(
            _ => new LoopbackHttpServer.CannedResponse(200, "<html>not json</html>"));

        Assert.Null(await Resolve(server).DescribeAsync(50.4501, 30.5234, cancellationToken));

        var warning = Assert.Single(_logs.Messages(LogLevel.Warning, GeocoderCategory));

        Assert.Contains("reverse lookup", warning, StringComparison.Ordinal);
        Assert.Contains("failed", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lookup_its_own_caller_cancels_on_the_wire_logs_no_failure()
    {
        // A caller giving up is not a provider failure and must not log a warning.
        var cancellationToken = TestContext.Current.CancellationToken;

        using var release = new ManualResetEventSlim(false);

        await using var server = LoopbackHttpServer.Start(_ =>
        {
            release.Wait(TimeSpan.FromSeconds(10));

            return new LoopbackHttpServer.CannedResponse(200, """{"display_name":"Хрещатик, 1"}""");
        });

        var geocoder = Resolve(server);

        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        giveUp.CancelAfter(TimeSpan.FromMilliseconds(200));

        Assert.Null(await geocoder.DescribeAsync(50.4501, 30.5234, giveUp.Token));

        release.Set();

        Assert.Single(server.Requests);
        Assert.Empty(_logs.Messages(LogLevel.Warning, GeocoderCategory));
    }

    [Theory]
    [InlineData(GeocoderOptions.EndpointConfigurationKey, "nominatim.example/reverse")]
    [InlineData(GeocoderOptions.EndpointConfigurationKey, "not a url")]
    [InlineData(GeocoderOptions.SearchEndpointConfigurationKey, "ftp://nominatim.example/search")]
    public void A_malformed_geocoder_endpoint_refuses_to_start_naming_the_variable(string key, string value)
    {
        var values = BaseConfiguration();
        values[key] = value;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddInfrastructure(
                new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
                new TestHostEnvironment()));

        Assert.Contains(key, exception.Message, StringComparison.Ordinal);
        Assert.Contains(key.Replace(":", "__", StringComparison.Ordinal), exception.Message, StringComparison.Ordinal);
        Assert.Contains("geocoding", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_geocoder_endpoint_starts_with_geocoding_turned_off(string blank)
    {
        // Compose forwards both keys bare, so blank is the ordinary "no geocoder" shape.
        var cancellationToken = TestContext.Current.CancellationToken;

        var values = BaseConfiguration();
        values[GeocoderOptions.EndpointConfigurationKey] = blank;
        values[GeocoderOptions.SearchEndpointConfigurationKey] = blank;

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(_logs));
        services.AddInfrastructure(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            new TestHostEnvironment());

        var provider = services.BuildServiceProvider();
        _providers.Add(provider);

        var geocoder = provider.GetRequiredService<IGeocoder>();

        Assert.Null(await geocoder.DescribeAsync(50.4501, 30.5234, cancellationToken));
        Assert.Empty(await geocoder.SearchAsync("Хрещатик", cancellationToken));
        Assert.Empty(_logs.Messages(LogLevel.Warning, GeocoderCategory));
    }

    private static Dictionary<string, string?> BaseConfiguration()
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = ValidConnectionString;

        return values;
    }

    private IGeocoder Resolve(
        LoopbackHttpServer server,
        int intervalMilliseconds = PacingInterval,
        int timeoutSeconds = 10)
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = ValidConnectionString;
        values["Geocoder:Endpoint"] = server.BaseAddress + "reverse";
        values["Geocoder:SearchEndpoint"] = server.BaseAddress + "search";
        values["Geocoder:UserAgent"] = UserAgent;
        values[GeocoderOptions.TimeoutSecondsConfigurationKey] =
            timeoutSeconds.ToString(CultureInfo.InvariantCulture);
        values[GeocoderOptions.MinimumRequestIntervalMillisecondsConfigurationKey] =
            intervalMilliseconds.ToString(CultureInfo.InvariantCulture);

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(_logs).SetMinimumLevel(LogLevel.Debug));
        services.AddInfrastructure(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            new TestHostEnvironment());

        var provider = services.BuildServiceProvider();

        _providers.Add(provider);

        return provider.GetRequiredService<IGeocoder>();
    }

    public void Dispose()
    {
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }

        _providers.Clear();

        GC.SuppressFinalize(this);
    }
}
