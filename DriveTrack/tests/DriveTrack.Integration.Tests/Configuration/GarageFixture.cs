using System.Net.Http.Headers;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using DriveTrack.Integration.Tests.Support;

[assembly: AssemblyFixture(typeof(DriveTrack.Integration.Tests.Configuration.GarageFixture))]

namespace DriveTrack.Integration.Tests.Configuration;

// The Testcontainers types arrive transitively through Testcontainers.PostgreSql: api.nuget.org is
// unreachable from this machine, so adding a PackageReference breaks restore. Containers start lazily
// because the build's filtered test run constructs this fixture too, and must not need Docker.
public sealed class GarageFixture : IAsyncLifetime
{
    private const int S3Port = 3900;

    private const int AdminPort = 3903;

    // The provisioning script posts to http://objects:3903, so the node must keep this alias.
    private const string NodeAlias = "objects";

    private const string InitService = "objects-init";

    private readonly Lazy<Task<GarageNode>> _node = new(
        StartAsync,
        LazyThreadSafetyMode.ExecutionAndPublication);

    // The container's host, not localhost: with a remote DOCKER_HOST the port is on the daemon's machine.
    public string S3Endpoint => EndpointFor(S3Port);

    public string AdminEndpoint => EndpointFor(AdminPort);

    public static string AccessKey => ComposeStack.EnvExample("ObjectStore__AccessKey");

    public static string SecretKey => ComposeStack.EnvExample("ObjectStore__SecretKey");

    public static string Bucket => ComposeStack.EnvExample("ObjectStore__Bucket");

    public static string Region => ComposeStack.EnvExample("ObjectStore__Region");

    public HttpClient CreateAdminClient()
    {
        var client = new HttpClient { BaseAddress = new Uri(AdminEndpoint + "/") };

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            ComposeStack.EnvExample("GARAGE_ADMIN_TOKEN"));

        return client;
    }

    public async Task<ObjectsInitRun> RunObjectsInitAsync(CancellationToken cancellationToken) =>
        await RunInitContainerAsync(Node.Network, ComposeStack.Dev.ObjectsInitScript, cancellationToken);

    public async Task<ObjectsInitRun> RunUnderInitEntrypointAsync(
        string script,
        CancellationToken cancellationToken) =>
        await RunInitContainerAsync(Node.Network, script, cancellationToken);

    // Deliberately empty: xUnit initializes assembly fixtures before filtering, so starting here would defeat the laziness.
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (!_node.IsValueCreated)
        {
            return;
        }

        var start = _node.Value;

        // A faulted start already cleaned up; awaiting it would report the same failure twice.
        if (start.IsFaulted || start.IsCanceled)
        {
            return;
        }

        var node = await start;

        try
        {
            await node.Container.DisposeAsync();
        }
        finally
        {
            // Dispose the network even if the container will not go, or every run leaks one.
            await node.Network.DisposeAsync();
        }
    }

    // Blocking is safe: xUnit v3 installs no synchronization context to deadlock against.
    private GarageNode Node => _node.Value.GetAwaiter().GetResult();

    private string EndpointFor(int port) =>
        "http://" + Node.Container.Hostname + ":" + Node.Container.GetMappedPublicPort(port);

    private static async Task<GarageNode> StartAsync()
    {
        var network = new NetworkBuilder().Build();

        await network.CreateAsync(CancellationToken.None);

        IContainer? container = null;

        // Everything after the network exists is guarded so a failing run leaks no Docker resources.
        try
        {
            container = new ContainerBuilder(ComposeStack.Dev.ImageOf(NodeAlias))

                // The image carries no entrypoint, so the binary is the command's first word.
                .WithCommand(ComposeStack.Dev.CommandOf(NodeAlias))

                .WithResourceMapping(
                    ComposeStack.GarageConfigBytes,
                    ComposeStack.Dev.GarageConfigMountTarget(NodeAlias))
                .WithNetwork(network)
                .WithNetworkAliases(NodeAlias)
                .WithEnvironment(EnvironmentOf(NodeAlias))
                .WithPortBinding(S3Port, true)
                .WithPortBinding(AdminPort, true)
                .Build();

            await container.StartAsync(CancellationToken.None);

            // No wait strategy beyond "running": the provisioning script already polls the admin API.
            var provisioning = await RunInitContainerAsync(
                network,
                ComposeStack.Dev.ObjectsInitScript,
                CancellationToken.None);

            if (provisioning.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "compose.dev.yaml's objects-init script failed to provision the Garage node "
                        + $"(exit code {provisioning.ExitCode}).{Environment.NewLine}{provisioning.Logs}");
            }

            return new GarageNode(network, container);
        }
        catch
        {
            if (container is not null)
            {
                await container.DisposeAsync();
            }

            await network.DisposeAsync();

            throw;
        }
    }

    private static IReadOnlyDictionary<string, string> EnvironmentOf(string service) =>
        ComposeStack.Dev.EnvironmentKeysOf(service)
            .ToDictionary(key => key, ComposeStack.EnvExample, StringComparer.Ordinal);

    private static async Task<ObjectsInitRun> RunInitContainerAsync(
        INetwork network,
        string script,
        CancellationToken cancellationToken)
    {
        var init = new ContainerBuilder(ComposeStack.Dev.ImageOf(InitService))
            .WithNetwork(network)

            // Read from compose because the flags are the contract: without -e a failed step still exits 0.
            .WithEntrypoint(ComposeStack.Dev.EntrypointOf(InitService))
            .WithCommand(script)
            .WithEnvironment(EnvironmentOf(InitService))

            // A one-shot container may have exited before StartAsync returns; the exit code is read below.
            .WithWaitStrategy(Wait.ForUnixContainer().AddCustomWaitStrategy(new Immediately()))
            .Build();

        try
        {
            try
            {
                await init.StartAsync(cancellationToken);
            }
            catch (ContainerNotRunningException)
            {
                // A non-zero exit fails Testcontainers' readiness check with an unhelpful exception;
                // the exit code and logs below report the real failure.
            }

            var exitCode = await init.GetExitCodeAsync(cancellationToken);
            var (standardOutput, standardError) = await init.GetLogsAsync(ct: cancellationToken);

            // Kept separate: a stdout without a trailing newline would splice onto stderr's first line.
            return new ObjectsInitRun(
                exitCode,
                standardOutput + Environment.NewLine + standardError);
        }
        finally
        {
            await init.DisposeAsync();
        }
    }

    public sealed record ObjectsInitRun(long ExitCode, string Logs);

    private sealed record GarageNode(INetwork Network, IContainer Container);

    private sealed class Immediately : IWaitUntil
    {
        public Task<bool> UntilAsync(IContainer container) => Task.FromResult(true);
    }
}
