using System.Text;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Objects;
using DriveTrack.Integration.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
