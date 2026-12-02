using System.Text;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Objects;
using DriveTrack.Integration.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DriveTrack.Integration.Tests.Configuration;

// No database: AddInfrastructure needs a connection string to be present, not reachable.
public class ObjectStoreAdapterTests : IDisposable
{
    private readonly List<ServiceProvider> _providers = [];

    private const string ValidConnectionString =
        "Host=localhost;Port=5432;Database=drivetrack;Username=drivetrack;Password=irrelevant";

    private const string Bucket = "drivetrack-proofs";

    private const string AccessKey = "GK0123456789abcdef01234567";

    private const string SecretKey =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task A_save_puts_the_object_path_style_under_the_configured_bucket()
    {
        // Without ForcePathStyle the SDK puts the bucket in the host name, which nothing resolves.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            string.Empty,
            "application/xml"));

        var store = Resolve(server);

        var key = store.NewKey("image/png");

        await store.SaveAsync(key, Content("evidence"), "image/png", cancellationToken);

        var request = Assert.Single(server.Requests);

        Assert.Equal("PUT", request.Method);
        Assert.StartsWith("/" + Bucket + "/proof/", request.Target, StringComparison.Ordinal);

        Assert.EndsWith(key, request.Target, StringComparison.Ordinal);
        Assert.StartsWith("proof/", key, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Minting_a_key_touches_the_node_not_at_all()
    {
        // NewKey must not touch the wire: a capture refused after minting would otherwise leave garbage.
        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            string.Empty,
            "application/xml"));

        var store = Resolve(server);

        var first = store.NewKey("image/png");
        var second = store.NewKey("image/png");

        Assert.Empty(server.Requests);

        Assert.NotEqual(first, second);

        // Makes the capture's real call, so "no requests" above is not vacuous.
        await store.SaveAsync(first, Content("evidence"), "image/png", TestContext.Current.CancellationToken);

        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task A_save_signs_for_the_configured_region_and_the_S3_service()
    {
        // A signature for the wrong region is a 403 that never mentions the region, so the credential
        // scope is checked on the way out.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            string.Empty,
            "application/xml"));

        var store = Resolve(server);

        await store.SaveAsync(store.NewKey("image/png"), Content("evidence"), "image/png", cancellationToken);

        var authorization = Assert.Single(server.Requests).Header("Authorization");

        Assert.NotNull(authorization);
        Assert.Contains("AWS4-HMAC-SHA256", authorization, StringComparison.Ordinal);
        Assert.Contains("/garage/s3/aws4_request", authorization, StringComparison.Ordinal);
        Assert.Contains("Credential=" + AccessKey, authorization, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_save_sends_the_bytes_as_one_signed_body_of_a_known_length()
    {
        // With chunk encoding on, the payload arrives in aws-chunked frames rather than as the bytes handed over.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            string.Empty,
            "application/xml"));

        var store = Resolve(server);

        await store.SaveAsync(store.NewKey("image/webp"), Content("докази"), "image/webp", cancellationToken);

        var request = Assert.Single(server.Requests);

        Assert.Equal("докази", request.BodyText);
        Assert.Equal(
            Encoding.UTF8.GetByteCount("докази").ToString(System.Globalization.CultureInfo.InvariantCulture),
            request.Header("Content-Length"));

        Assert.Equal("image/webp", request.Header("Content-Type"));

        Assert.DoesNotContain(
            "aws-chunked",
            request.Header("Content-Encoding") ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_object_round_trips_through_the_adapter()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(request =>
            request.Method == "GET"
                ? new LoopbackHttpServer.CannedResponse(200, "докази", "image/png")
                : new LoopbackHttpServer.CannedResponse(200, string.Empty, "application/xml"));

        var store = Resolve(server);

        var key = store.NewKey("image/png");

        await store.SaveAsync(key, Content("докази"), "image/png", cancellationToken);

        await using var content = await store.OpenAsync(key, cancellationToken);

        Assert.NotNull(content);

        using var reader = new StreamReader(content, Encoding.UTF8);

        Assert.Equal("докази", await reader.ReadToEndAsync(cancellationToken));

        var read = server.Requests.Single(request => request.Method == "GET");

        Assert.Equal("/" + Bucket + "/" + key, read.Target);
    }

    [Fact]
    public async Task A_key_the_store_does_not_hold_answers_no_stream_rather_than_throwing()
    {
        // A row can outlive its object if a bucket is emptied out of band; the caller turns null into 404.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            404,
            "<Error><Code>NoSuchKey</Code></Error>",
            "application/xml"));

        Assert.Null(await Resolve(server).OpenAsync("proof/missing", cancellationToken));
    }

    [Fact]
    public async Task A_store_that_refuses_the_write_throws_rather_than_reporting_success()
    {
        // Unlike the geocoder, a failed save must throw, or a capture would claim proof it does not hold.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            403,
            "<Error><Code>AccessDenied</Code></Error>",
            "application/xml"));

        var store = Resolve(server);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            store.SaveAsync(store.NewKey("image/png"), Content("evidence"), "image/png", cancellationToken));
    }

    [Fact]
    public async Task A_delete_of_a_key_the_node_does_not_hold_completes_as_deleted()
    {
        // The sweep may race another run or an emptied bucket; "already gone" is the outcome it wanted.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            404,
            "<Error><Code>NoSuchKey</Code></Error>",
            "application/xml"));

        await Resolve(server).DeleteAsync("proof/missing", cancellationToken);

        var request = Assert.Single(server.Requests);

        Assert.Equal("DELETE", request.Method);
        Assert.Equal("/" + Bucket + "/proof/missing", request.Target);
    }

    [Fact]
    public async Task A_delete_against_a_bucket_the_node_does_not_hold_throws()
    {
        // Also a 404, but a misconfigured bucket must never read as "deleted".
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            404,
            "<Error><Code>NoSuchBucket</Code></Error>",
            "application/xml"));

        var failure = await Assert.ThrowsAsync<Amazon.S3.AmazonS3Exception>(() =>
            Resolve(server).DeleteAsync("proof/any", cancellationToken));

        Assert.Equal("NoSuchBucket", failure.ErrorCode);
    }

    [Fact]
    public async Task A_delete_the_node_refuses_throws_rather_than_counting_as_deleted()
    {
        // Only "missing" is swallowed; a refusal must reach the sweep so it reports the failure.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            403,
            "<Error><Code>AccessDenied</Code></Error>",
            "application/xml"));

        await Assert.ThrowsAnyAsync<Exception>(() =>
            Resolve(server).DeleteAsync("proof/refused", cancellationToken));
    }

    [Fact]
    public async Task A_listing_follows_the_continuation_token_to_the_last_page()
    {
        // Stopping after the first page would leave every later orphan in the bucket for good.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(request =>
            new LoopbackHttpServer.CannedResponse(
                200,
                request.Target.Contains("continuation-token=page-2", StringComparison.Ordinal)
                    ? ListPage(truncated: false, next: null, ("proof/b.png", "2026-11-02T08:30:00.000Z"))
                    : ListPage(truncated: true, next: "page-2", ("proof/a.png", "2026-11-01T10:00:00.000Z")),
                "application/xml"));

        var listed = new List<StoredObject>();

        await foreach (var stored in Resolve(server).ListAsync("proof/", cancellationToken))
        {
            listed.Add(stored);
        }

        Assert.Equal(["proof/a.png", "proof/b.png"], listed.Select(stored => stored.Key));

        // The wire's instant, not one shifted by this machine's zone.
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero), listed[0].LastModified);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 8, 30, 0, TimeSpan.Zero), listed[1].LastModified);

        Assert.Equal(2, server.Requests.Count);
        Assert.All(server.Requests, request =>
        {
            Assert.Equal("GET", request.Method);
            Assert.StartsWith("/" + Bucket, request.Target, StringComparison.Ordinal);
            Assert.Contains("list-type=2", request.Target, StringComparison.Ordinal);
            Assert.Contains("prefix=proof%2F", request.Target, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_truncated_page_with_no_continuation_token_throws_rather_than_ending_early()
    {
        // The rest of the listing exists but cannot be asked for; reporting the first page as the whole would lie.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            ListPage(truncated: true, next: null, ("proof/a.png", "2026-11-01T10:00:00.000Z")),
            "application/xml"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in Resolve(server).ListAsync("proof/", cancellationToken))
            {
            }
        });

        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task A_listed_entry_without_a_date_counts_as_brand_new()
    {
        // An unknown age must never look old enough to reclaim.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            200,
            ListPage(truncated: false, next: null, ("proof/undated.png", null)),
            "application/xml"));

        var listed = new List<StoredObject>();

        await foreach (var stored in Resolve(server).ListAsync("proof/", cancellationToken))
        {
            listed.Add(stored);
        }

        var entry = Assert.Single(listed);

        Assert.Equal("proof/undated.png", entry.Key);
        Assert.Equal(DateTimeOffset.MaxValue, entry.LastModified);
    }

    [Fact]
    public async Task A_listing_the_node_refuses_throws_rather_than_ending_early()
    {
        // A short listing read as complete is harmless, but a silent one would hide a broken grant.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = LoopbackHttpServer.Start(_ => new LoopbackHttpServer.CannedResponse(
            403,
            "<Error><Code>AccessDenied</Code></Error>",
            "application/xml"));

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var _ in Resolve(server).ListAsync("proof/", cancellationToken))
            {
            }
        });
    }

    [Fact]
    public void The_sweep_is_registered_with_a_configured_store()
    {
        var services = Registrations(new Dictionary<string, string?>
        {
            [ObjectStoreOptions.ServiceUrlConfigurationKey] = "http://objects:3900",
            [ObjectStoreOptions.AccessKeyConfigurationKey] = AccessKey,
            [ObjectStoreOptions.SecretKeyConfigurationKey] = SecretKey,
            [ObjectStoreOptions.BucketConfigurationKey] = Bucket,
        });

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IProofAssetSweeper));
        Assert.Contains(
            services,
            descriptor => descriptor.ServiceType == typeof(IHostedService)
                && descriptor.ImplementationType == typeof(ProofAssetSweepWorker));

        // Resolved, not just listed: a dependency nothing registers would only fail at host start.
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        Assert.NotNull(provider.GetRequiredService<IProofAssetSweeper>());
        Assert.Contains(provider.GetServices<IHostedService>(), hosted => hosted is ProofAssetSweepWorker);

        var options = provider.GetRequiredService<IOptions<ProofAssetSweepOptions>>().Value;

        Assert.Equal(TimeSpan.FromHours(1), options.Grace);
        Assert.Equal(TimeSpan.FromHours(24), options.Interval);
        Assert.Equal(TimeSpan.FromMinutes(1), options.FirstRunDelay);
    }

    [Fact]
    public void The_sweep_reads_its_timings_from_configuration()
    {
        var services = Registrations(new Dictionary<string, string?>
        {
            [ObjectStoreOptions.ServiceUrlConfigurationKey] = "http://objects:3900",
            [ObjectStoreOptions.AccessKeyConfigurationKey] = AccessKey,
            [ObjectStoreOptions.SecretKeyConfigurationKey] = SecretKey,
            [ObjectStoreOptions.BucketConfigurationKey] = Bucket,
            [ProofAssetSweepOptions.GraceConfigurationKey] = "02:00:00",
            [ProofAssetSweepOptions.IntervalConfigurationKey] = "06:00:00",
            [ProofAssetSweepOptions.FirstRunDelayConfigurationKey] = "00:00:10",
        });

        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<ProofAssetSweepOptions>>().Value;

        Assert.Equal(TimeSpan.FromHours(2), options.Grace);
        Assert.Equal(TimeSpan.FromHours(6), options.Interval);
        Assert.Equal(TimeSpan.FromSeconds(10), options.FirstRunDelay);
    }

    [Theory]
    [InlineData(ProofAssetSweepOptions.GraceConfigurationKey, "00:00:00")]
    [InlineData(ProofAssetSweepOptions.IntervalConfigurationKey, "-01:00:00")]
    [InlineData(ProofAssetSweepOptions.FirstRunDelayConfigurationKey, "soon")]
    [InlineData(ProofAssetSweepOptions.IntervalConfigurationKey, "60.00:00:00")]
    public void A_sweep_timing_that_is_not_a_usable_duration_throws_naming_the_variable(
        string key,
        string value)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => Registrations(
            new Dictionary<string, string?>
            {
                [ObjectStoreOptions.ServiceUrlConfigurationKey] = "http://objects:3900",
                [ObjectStoreOptions.AccessKeyConfigurationKey] = AccessKey,
                [ObjectStoreOptions.SecretKeyConfigurationKey] = SecretKey,
                [ObjectStoreOptions.BucketConfigurationKey] = Bucket,
                [key] = value,
            }));

        Assert.Contains(key.Replace(":", "__", StringComparison.Ordinal), failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_first_run_delay_of_zero_is_accepted_as_run_at_once()
    {
        var services = Registrations(new Dictionary<string, string?>
        {
            [ObjectStoreOptions.ServiceUrlConfigurationKey] = "http://objects:3900",
            [ObjectStoreOptions.AccessKeyConfigurationKey] = AccessKey,
            [ObjectStoreOptions.SecretKeyConfigurationKey] = SecretKey,
            [ObjectStoreOptions.BucketConfigurationKey] = Bucket,
            [ProofAssetSweepOptions.FirstRunDelayConfigurationKey] = "00:00:00",
        });

        using var provider = services.BuildServiceProvider();

        Assert.Equal(
            TimeSpan.Zero,
            provider.GetRequiredService<IOptions<ProofAssetSweepOptions>>().Value.FirstRunDelay);
    }

    [Fact]
    public void The_sweep_is_not_registered_without_a_store()
    {
        // Every run would only log the same "no object store" failure.
        var services = Registrations(new Dictionary<string, string?>());

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IProofAssetSweeper));
        Assert.DoesNotContain(
            services,
            descriptor => descriptor.ImplementationType == typeof(ProofAssetSweepWorker));
    }

    [Fact]
    public async Task An_unconfigured_store_refuses_by_name_rather_than_reaching_somebody_elses()
    {
        // The SDK's default endpoint is Amazon S3, so blank is refused. NewKey refuses too, because a
        // capture calls it first.
        var cancellationToken = TestContext.Current.CancellationToken;

        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = ValidConnectionString;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            new TestHostEnvironment());

        var provider = services.BuildServiceProvider();
        _providers.Add(provider);

        var store = provider.GetRequiredService<IAssetStore>();

        var minting = Assert.Throws<InvalidOperationException>(() => store.NewKey("image/png"));

        Assert.Contains("ObjectStore__ServiceUrl", minting.Message, StringComparison.Ordinal);

        var writing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.SaveAsync("proof/never-minted", Content("evidence"), "image/png", cancellationToken));

        Assert.Contains("ObjectStore__ServiceUrl", writing.Message, StringComparison.Ordinal);
    }

    private IAssetStore Resolve(LoopbackHttpServer server)
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = ValidConnectionString;

        // The SDK appends its own slash; two would add an empty path segment before the bucket.
        values[ObjectStoreOptions.ServiceUrlConfigurationKey] = server.BaseAddress.TrimEnd('/');
        values["ObjectStore:Region"] = "garage";
        values["ObjectStore:AccessKey"] = AccessKey;
        values["ObjectStore:SecretKey"] = SecretKey;
        values[ObjectStoreOptions.BucketConfigurationKey] = Bucket;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            new TestHostEnvironment());

        var provider = services.BuildServiceProvider();

        _providers.Add(provider);

        return provider.GetRequiredService<IAssetStore>();
    }

    private static ServiceCollection Registrations(Dictionary<string, string?> settings)
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = ValidConnectionString;

        foreach (var setting in settings)
        {
            values[setting.Key] = setting.Value;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            new TestHostEnvironment());

        return services;
    }

    private static string ListPage(bool truncated, string? next, params (string Key, string? Modified)[] objects)
    {
        // A null date leaves the element out, as a node that does not report one would.
        var contents = string.Concat(objects.Select(entry =>
            "<Contents><Key>" + entry.Key + "</Key>"
                + (entry.Modified is null ? string.Empty : "<LastModified>" + entry.Modified + "</LastModified>")
                + "<ETag>\"etag\"</ETag><Size>3</Size>"
                + "<StorageClass>STANDARD</StorageClass></Contents>"));

        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>"
            + "<ListBucketResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">"
            + "<Name>" + Bucket + "</Name><Prefix>proof/</Prefix>"
            + "<KeyCount>" + objects.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "</KeyCount>"
            + "<MaxKeys>1000</MaxKeys>"
            + "<IsTruncated>" + (truncated ? "true" : "false") + "</IsTruncated>"
            + (next is null ? string.Empty : "<NextContinuationToken>" + next + "</NextContinuationToken>")
            + contents
            + "</ListBucketResult>";
    }

    private static MemoryStream Content(string text) => new(Encoding.UTF8.GetBytes(text));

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
