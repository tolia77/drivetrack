using System.Net;
using System.Net.Http.Json;
using DriveTrack.Application.Chat;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Architecture;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Web.Api.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Authorization;

public class HubBoundaryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_handshake_with_no_credentials_is_refused_and_reaches_no_hub_method()
    {
        // The status is the contract: 401, not the cookie handler's redirect to a sign-in page.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        using (var negotiate = await world.Client.PostAsJsonAsync(
                   new Uri("/hubs/chat/negotiate?negotiateVersion=1", UriKind.Relative),
                   new { },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, negotiate.StatusCode);
        }

        await using var connection = Build(world, token: null);

        await Assert.ThrowsAnyAsync<Exception>(() => connection.StartAsync(cancellationToken));
    }

    [Fact]
    public void No_controller_can_answer_a_message_so_the_hub_is_the_only_door_to_history()
    {
        // A dependency check, not a route-name scan: no controller may take IChatService.
        var controllers = LayerAssemblies.Resolve("DriveTrack.Web")
            .GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Where(typeof(ControllerBase).IsAssignableFrom)
            .ToArray();

        Assert.NotEmpty(controllers);

        var reachers = controllers
            .Where(type => type.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Any(parameter => parameter.ParameterType == typeof(IChatService)))
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(reachers);
    }

    [Fact]
    public async Task A_client_and_an_administrator_reach_no_thread_and_no_roster()
    {
        // Admin is refused here and nowhere else in the system.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        foreach (var role in new[] { UserRole.Client, UserRole.Admin })
        {
            await using var connection = await ConnectAsync(world, world.TokenFor(role), cancellationToken);

            AssertRefusal(
                await Assert.ThrowsAsync<HubException>(() =>
                    connection.InvokeAsync<IReadOnlyList<ChatThreadSummary>>("ListThreads", cancellationToken)),
                ErrorCode.AUTH_FORBIDDEN);

            AssertRefusal(
                await Assert.ThrowsAsync<HubException>(() =>
                    connection.InvokeAsync<ChatThread>(
                        "JoinThread", world.DriverA.DriverId, cancellationToken)),
                ErrorCode.AUTH_FORBIDDEN);

            AssertRefusal(
                await Assert.ThrowsAsync<HubException>(() =>
                    connection.InvokeAsync("Send", world.DriverA.DriverId, "чуже", cancellationToken)),
                ErrorCode.AUTH_FORBIDDEN);
        }
    }

    [Fact]
    public async Task Another_driver_is_refused_the_thread_a_participant_can_read()
    {
        // The group-membership consequence is covered by ChatHubTests; a send here would write a row.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        await using var intruder = await ConnectAsync(world, world.DriverB.Token, cancellationToken);

        AssertRefusal(
            await Assert.ThrowsAsync<HubException>(() =>
                intruder.InvokeAsync<ChatThread>("JoinThread", world.DriverA.DriverId, cancellationToken)),
            ErrorCode.AUTH_FORBIDDEN);

        await using var desk = await ConnectAsync(world, world.DispatcherToken, cancellationToken);

        var thread = await desk.InvokeAsync<ChatThread>(
            "JoinThread", world.DriverA.DriverId, cancellationToken);

        Assert.Contains(thread.Messages, message => message.Id == world.MessageId);
    }

    [Fact]
    public async Task Leaving_a_thread_nobody_may_read_is_allowed_and_grants_nothing()
    {
        // LeaveThread reaches no guard on purpose; this pins that it neither throws nor grants anything.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        foreach (var token in new[]
        {
            world.TokenFor(UserRole.Client),
            world.TokenFor(UserRole.Admin),
            world.DriverB.Token,
        })
        {
            await using var connection = await ConnectAsync(world, token, cancellationToken);

            await connection.InvokeAsync("LeaveThread", world.DriverA.DriverId, cancellationToken);

            AssertRefusal(
                await Assert.ThrowsAsync<HubException>(() =>
                    connection.InvokeAsync<ChatThread>(
                        "JoinThread", world.DriverA.DriverId, cancellationToken)),
                ErrorCode.AUTH_FORBIDDEN);
        }
    }

    [Fact]
    public async Task An_anonymous_caller_cannot_reach_leave_thread_either()
    {
        // Only the connection can be asserted: the SignalR client refuses invoking on an unstarted one locally.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        await using var connection = Build(world, token: null);

        await Assert.ThrowsAnyAsync<Exception>(() => connection.StartAsync(cancellationToken));
    }

    private static void AssertRefusal(HubException failure, ErrorCode expected)
    {
        Assert.Contains(expected.ToString(), failure.Message, StringComparison.Ordinal);

        foreach (var leak in new[] { "   at ", "SELECT ", "Npgsql", "DriveTrack.Application" })
        {
            Assert.DoesNotContain(leak, failure.Message, StringComparison.Ordinal);
        }
    }

    private static async Task<HubConnection> ConnectAsync(
        AuthorizationWorld world,
        string token,
        CancellationToken cancellationToken)
    {
        var connection = Build(world, token);

        await connection.StartAsync(cancellationToken);

        return connection;
    }

    /// <summary>Long polling: TestServer has no socket to upgrade.</summary>
    private static HubConnection Build(AuthorizationWorld world, string? token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(world.Factory.Server.BaseAddress, "hubs/chat"), options =>
            {
                options.HttpMessageHandlerFactory = _ => world.Factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;

                if (token is not null)
                {
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                }
            })
            .AddJsonProtocol(options =>
            {
                // Needed so typed ids round-trip as numbers.
                WireJson.AddTypedIds(options.PayloadSerializerOptions);
            })
            .Build();
}
