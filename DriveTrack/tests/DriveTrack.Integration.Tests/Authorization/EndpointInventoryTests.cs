using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.SideEffects;
using DriveTrack.Integration.Tests.Architecture;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Authorization;

/// <summary>
/// There is no fallback authorization policy, so an endpoint without metadata is anonymous by
/// omission. These tests close the matrix and the allowlists against the live routing table.
/// </summary>
public class EndpointInventoryTests(PostgresFixture postgres)
{
    /// <summary>
    /// sign-out and set-culture are anonymous on purpose (expired sessions, the sign-in screen) and check
    /// antiforgery by hand; the hub routes are covered by ChatHub's own [Authorize].
    /// </summary>
    private static readonly string[] NonMatrixRoutes =
        ["hubs/chat", "hubs/chat/negotiate", "set-culture", "sign-out"];

    [Fact]
    public async Task Every_rest_endpoint_the_host_publishes_has_a_row_in_the_matrix()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var published = RestEndpoints(world).SelectMany(Keys).ToHashSet(StringComparer.Ordinal);
        var declared = EndpointMatrix.Rows.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);

        Assert.Empty(published.Except(declared, StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Empty(declared.Except(published, StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_anonymous_rest_allowlist_is_exactly_registration_and_sign_in()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var anonymous = RestEndpoints(world)
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .SelectMany(Keys)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["POST api/auth/register", "POST api/auth/sign-in"], anonymous);
    }

    [Fact]
    public async Task No_rest_endpoint_is_anonymous_merely_because_nobody_wrote_an_attribute()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var unguarded = RestEndpoints(world)
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAuthorizeData>() is null)
            .SelectMany(Keys)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(unguarded);
    }

    [Fact]
    public async Task The_routes_that_are_neither_rest_nor_screen_are_the_four_that_were_argued_for()
    {
        // Framework plumbing is excluded by kind, not name; any further route of ours must be listed.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var ours = Endpoints(world)
            .OfType<RouteEndpoint>()
            .Where(endpoint => !IsRest(endpoint))
            .Where(endpoint => !IsScreen(endpoint))
            .Where(endpoint => !IsFrameworkPlumbing(endpoint))

            // Drop only ApiFactory's probe controllers, by assembly, so a product controller elsewhere still fails.
            .Where(endpoint =>
                endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not { } action
                || action.ControllerTypeInfo.Assembly != typeof(ApiFactory).Assembly)
            .Select(Template)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(NonMatrixRoutes.Order(StringComparer.Ordinal).ToArray(), ours);
    }

    [Fact]
    public void The_one_unguarded_application_component_is_reachable_from_no_adapter()
    {
        // Scans compiled TypeRefs. The interface matters most: an adapter injecting
        // IDeliverySideEffectRunner emits a TypeRef for the interface, not the class.
        var names = new[] { nameof(DeliverySideEffectRunner), nameof(IDeliverySideEffectRunner) };

        var infrastructure = ReferencedTypeNames(LayerAssemblies.Resolve("DriveTrack.Infrastructure"));
        var web = ReferencedTypeNames(LayerAssemblies.Resolve("DriveTrack.Web"));

        foreach (var name in names)
        {
            // Positive control: Infrastructure does reference both names.
            Assert.Contains(name, infrastructure, StringComparer.Ordinal);
            Assert.DoesNotContain(name, web, StringComparer.Ordinal);
        }
    }

    private static IReadOnlyCollection<string> ReferencedTypeNames(Assembly assembly)
    {
        using var stream = File.OpenRead(assembly.Location);
        using var reader = new PEReader(stream);

        var metadata = reader.GetMetadataReader();

        return metadata.TypeReferences
            .Select(handle => metadata.GetString(metadata.GetTypeReference(handle).Name))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<Endpoint> Endpoints(AuthorizationWorld world) =>
        world.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

    private static IEnumerable<RouteEndpoint> RestEndpoints(AuthorizationWorld world) =>
        Endpoints(world).OfType<RouteEndpoint>().Where(IsRest);

    private static bool IsRest(RouteEndpoint endpoint)
    {
        if (endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action)
        {
            return action.ControllerTypeInfo.Assembly == LayerAssemblies.Resolve("DriveTrack.Web");
        }

        return Template(endpoint).StartsWith("proof-assets/", StringComparison.Ordinal);
    }

    /// <summary>Matched by type name: some framework endpoint metadata types are internal.</summary>
    private static bool IsScreen(RouteEndpoint endpoint) => HasMetadata(endpoint, "ComponentTypeMetadata");

    private static bool IsFrameworkPlumbing(RouteEndpoint endpoint)
    {
        var template = Template(endpoint);

        return HasMetadata(endpoint, "StaticAssetDescriptor")
            || HasMetadata(endpoint, "FallbackMetadata")
            || template.StartsWith("_blazor", StringComparison.Ordinal)
            || template.StartsWith("_framework", StringComparison.Ordinal);
    }

    private static bool HasMetadata(Endpoint endpoint, string typeName) =>
        endpoint.Metadata.Any(item =>
            string.Equals(item?.GetType().Name, typeName, StringComparison.Ordinal));

    private static string Template(RouteEndpoint endpoint) =>
        endpoint.RoutePattern.RawText?.TrimStart('/') ?? string.Empty;

    /// <summary>One key per declared verb, so a second verb on a route cannot slip past the matrix.</summary>
    private static IEnumerable<string> Keys(RouteEndpoint endpoint)
    {
        var verbs = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
        var template = Template(endpoint);

        return verbs is null or { Count: 0 }
            ? ["ANY " + template]
            : verbs.Select(verb => verb + " " + template);
    }
}
