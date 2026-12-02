using System.Net;
using System.Text;
using System.Text.Json;
using Amazon.S3;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Objects;
using DriveTrack.Integration.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Integration.Tests.Configuration;

// One class, so cases run serially against the shared node: one re-runs the provisioning.
public class ObjectStoreDaemonTests(GarageFixture garage) : IDisposable
{
    private readonly List<ServiceProvider> _providers = [];

    private const string ValidConnectionString =
        "Host=localhost;Port=5432;Database=drivetrack;Username=drivetrack;Password=irrelevant";

    [Fact]
    public async Task An_object_round_trips_through_a_real_node()
    {
        // Non-ASCII bytes, because a store that mangled the encoding would round-trip ASCII perfectly.
        var cancellationToken = TestContext.Current.CancellationToken;

        var bytes = Encoding.UTF8.GetBytes("докази-proof-of-delivery");

        var store = Resolve(GarageFixture.Bucket);

        using var upload = new MemoryStream(bytes);

        var key = store.NewKey("image/png");

        Assert.StartsWith("proof/", key, StringComparison.Ordinal);
        Assert.EndsWith(".png", key, StringComparison.Ordinal);

        await store.SaveAsync(key, upload, "image/png", cancellationToken);

        await using var content = await store.OpenAsync(key, cancellationToken);

        Assert.NotNull(content);

        using var buffer = new MemoryStream();

        await content.CopyToAsync(buffer, cancellationToken);

        Assert.Equal(bytes, buffer.ToArray());
    }

    [Fact]
    public async Task A_key_the_node_does_not_hold_answers_no_stream_rather_than_throwing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.Null(await Resolve(GarageFixture.Bucket)
            .OpenAsync("proof/does-not-exist", cancellationToken));
    }

    [Fact]
    public async Task A_listing_names_each_saved_object_under_the_prefix_with_a_recent_date()
    {
        // The key's read grant must cover ListObjectsV2, or the sweep could never see what to reclaim.
        var cancellationToken = TestContext.Current.CancellationToken;

        var store = Resolve(GarageFixture.Bucket);

        var first = store.NewKey("image/png");
        var second = store.NewKey("image/png");

        foreach (var key in new[] { first, second })
        {
            using var upload = new MemoryStream(Encoding.UTF8.GetBytes("evidence"));

            await store.SaveAsync(key, upload, "image/png", cancellationToken);
        }

        var listed = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);

        await foreach (var stored in store.ListAsync("proof/", cancellationToken))
        {
            listed[stored.Key] = stored.LastModified;
        }

        Assert.Contains(first, listed.Keys);
        Assert.Contains(second, listed.Keys);
        Assert.All(listed.Keys, key => Assert.StartsWith("proof/", key, StringComparison.Ordinal));

        // A date read in the wrong zone would be hours off; the node and this machine share a clock.
        var age = TimeProvider.System.GetUtcNow() - listed[first];

        Assert.True(
            age.Duration() < TimeSpan.FromMinutes(10),
            $"'{first}' was listed as last modified at {listed[first]:O}, {age} from now.");
    }

    [Fact]
    public async Task A_deleted_object_is_gone_and_deleting_it_again_succeeds()
    {
        // The key's write grant must cover DeleteObject; the second delete pins idempotence on a real node.
        var cancellationToken = TestContext.Current.CancellationToken;

        var store = Resolve(GarageFixture.Bucket);

        var doomed = store.NewKey("image/png");
        var kept = store.NewKey("image/png");

        foreach (var key in new[] { doomed, kept })
        {
            using var upload = new MemoryStream(Encoding.UTF8.GetBytes("evidence"));

            await store.SaveAsync(key, upload, "image/png", cancellationToken);
        }

        await store.DeleteAsync(doomed, cancellationToken);

        Assert.Null(await store.OpenAsync(doomed, cancellationToken));

        await using (var survivor = await store.OpenAsync(kept, cancellationToken))
        {
            Assert.NotNull(survivor);
        }

        var listed = new List<string>();

        await foreach (var stored in store.ListAsync("proof/", cancellationToken))
        {
            listed.Add(stored.Key);
        }

        Assert.DoesNotContain(doomed, listed);
        Assert.Contains(kept, listed);

        await store.DeleteAsync(doomed, cancellationToken);
    }

    [Fact]
    public async Task The_bucket_compose_declares_exists_on_the_node()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var state = await ReadProvisionedStateAsync(cancellationToken);

        Assert.True(
            state.BucketId.Length == 64 && state.BucketId.All(Uri.IsHexDigit),
            $"'{state.BucketId}' is not a Garage bucket id.");
    }

    [Fact]
    public async Task The_S3_key_compose_declares_was_imported_under_that_exact_id()
    {
        // Imported rather than created, so the key id is predictable and .env needs no hand edit.
        var cancellationToken = TestContext.Current.CancellationToken;

        var (status, body) = await AdminAsync(
            "v2/GetKeyInfo?id=" + Uri.EscapeDataString(GarageFixture.AccessKey),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, status);

        using var document = JsonDocument.Parse(body);

        // Parsed rather than searched: Garage echoes the request, so the raw body always contains the id.
        Assert.True(
            document.RootElement.TryGetProperty("accessKeyId", out var id)
                && id.ValueKind == JsonValueKind.String,
            $"GetKeyInfo answered no accessKeyId: {body}");

        Assert.Equal(GarageFixture.AccessKey, id.GetString());
    }

    [Fact]
    public async Task The_key_may_read_and_write_the_bucket_and_does_not_own_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var state = await ReadProvisionedStateAsync(cancellationToken);

        AssertGrantedPermissions(state);
    }

    [Fact]
    public async Task Provisioning_the_node_a_second_time_succeeds_and_changes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var before = await ReadProvisionedStateAsync(cancellationToken);

        var run = await garage.RunObjectsInitAsync(cancellationToken);

        Assert.True(
            run.ExitCode == 0,
            $"Re-running compose.dev.yaml's objects-init script exited {run.ExitCode}:"
                + Environment.NewLine
                + run.Logs);

        var after = await ReadProvisionedStateAsync(cancellationToken);

        // The layout version matters most: applying the layout is the script's one step not idempotent by nature.
        Assert.Equal(before, after);

        AssertGrantedPermissions(after);
    }

    [Fact]
    public async Task The_shell_flags_compose_runs_the_provisioning_under_stop_it_at_the_first_failure()
    {
        // A healthy run never fails a step, so this is the only case that pins the entrypoint's -e:
        // without it a failed step still exits 0.
        var cancellationToken = TestContext.Current.CancellationToken;

        var run = await garage.RunUnderInitEntrypointAsync(
            "false\necho 'ran on past the failed step'\n",
            cancellationToken);

        Assert.True(
            run.ExitCode != 0,
            "A failed step did not fail the script:" + Environment.NewLine + run.Logs);

        Assert.DoesNotContain("ran on past the failed step", run.Logs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_write_to_a_bucket_nobody_created_throws()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var store = Resolve(GarageFixture.Bucket + "-was-never-created");

        // The code, not just a throw: an unconfigured store or unreachable node would also throw.
        using var upload = new MemoryStream(Encoding.UTF8.GetBytes("evidence"));

        var failure = await Assert.ThrowsAsync<AmazonS3Exception>(() =>
            store.SaveAsync(store.NewKey("image/png"), upload, "image/png", cancellationToken));

        Assert.Equal(HttpStatusCode.NotFound, failure.StatusCode);
        Assert.Equal("NoSuchBucket", failure.ErrorCode);
    }

    private sealed record ProvisionedState(
        string BucketId,
        bool Read,
        bool Write,
        bool Owner,
        long LayoutVersion);

    private async Task<ProvisionedState> ReadProvisionedStateAsync(CancellationToken cancellationToken)
    {
        var (bucketStatus, bucketBody) = await AdminAsync(
            "v2/GetBucketInfo?globalAlias=" + Uri.EscapeDataString(GarageFixture.Bucket),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, bucketStatus);

        using var bucket = JsonDocument.Parse(bucketBody);

        Assert.True(
            bucket.RootElement.TryGetProperty("id", out var id)
                && id.ValueKind == JsonValueKind.String,
            $"GetBucketInfo answered no bucket id: {bucketBody}");

        Assert.True(
            bucket.RootElement.TryGetProperty("keys", out var keys)
                && keys.ValueKind == JsonValueKind.Array,
            $"GetBucketInfo listed no keys for the bucket: {bucketBody}");

        JsonElement? granted = null;

        foreach (var candidate in keys.EnumerateArray())
        {
            if (candidate.TryGetProperty("accessKeyId", out var keyId)
                && string.Equals(keyId.GetString(), GarageFixture.AccessKey, StringComparison.Ordinal))
            {
                granted = candidate;
                break;
            }
        }

        Assert.True(
            granted.HasValue,
            $"'{GarageFixture.AccessKey}' holds no grant on '{GarageFixture.Bucket}': {bucketBody}");

        Assert.True(
            granted.Value.TryGetProperty("permissions", out var permissions)
                && permissions.ValueKind == JsonValueKind.Object,
            $"'{GarageFixture.AccessKey}'s grant carries no permissions: {bucketBody}");

        var (layoutStatus, layoutBody) = await AdminAsync("v2/GetClusterLayout", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, layoutStatus);

        using var layout = JsonDocument.Parse(layoutBody);

        Assert.True(
            layout.RootElement.TryGetProperty("version", out var version)
                && version.ValueKind == JsonValueKind.Number,
            $"GetClusterLayout answered no version: {layoutBody}");

        return new ProvisionedState(
            id.GetString() ?? string.Empty,
            Flag(permissions, "read", bucketBody),
            Flag(permissions, "write", bucketBody),
            Flag(permissions, "owner", bucketBody),
            version.GetInt64());
    }

    private static void AssertGrantedPermissions(ProvisionedState state)
    {
        Assert.True(state.Read, "read was not granted.");
        Assert.True(state.Write, "write was not granted.");
        Assert.False(state.Owner, "owner was granted.");
    }

    private static bool Flag(JsonElement permissions, string name, string body)
    {
        Assert.True(
            permissions.TryGetProperty(name, out var flag)
                && flag.ValueKind is JsonValueKind.True or JsonValueKind.False,
            $"The grant carries no '{name}' permission: {body}");

        return flag.GetBoolean();
    }

    private async Task<(HttpStatusCode Status, string Body)> AdminAsync(
        string path,
        CancellationToken cancellationToken)
    {
        using var client = garage.CreateAdminClient();
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);

        return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private IAssetStore Resolve(string bucket)
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = ValidConnectionString;

        // The SDK appends its own slash; two would add an empty path segment before the bucket.
        values[ObjectStoreOptions.ServiceUrlConfigurationKey] = garage.S3Endpoint.TrimEnd('/');
        values["ObjectStore:Region"] = GarageFixture.Region;
        values[ObjectStoreOptions.AccessKeyConfigurationKey] = GarageFixture.AccessKey;
        values[ObjectStoreOptions.SecretKeyConfigurationKey] = GarageFixture.SecretKey;
        values[ObjectStoreOptions.BucketConfigurationKey] = bucket;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            new TestHostEnvironment());

        var provider = services.BuildServiceProvider();

        _providers.Add(provider);

        return provider.GetRequiredService<IAssetStore>();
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
