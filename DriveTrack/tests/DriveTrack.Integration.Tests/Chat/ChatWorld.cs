using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Chat;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Shifts;
using DriveTrack.Domain.Vehicles;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Api.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Chat;

internal sealed record Participant(int UserId, int? DriverId, string Token, string Email);

internal sealed class ChatWorld : IAsyncDisposable
{
    private readonly List<HubConnection> _connections = [];

    private ChatWorld(ApiFactory factory, HttpClient client)
    {
        Factory = factory;
        Client = client;
    }

    public ApiFactory Factory { get; }

    public HttpClient Client { get; }

    public static async Task<ChatWorld> CreateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var factory = await AdministrationApi.CreateHostAsync(connectionString, cancellationToken);

        return new ChatWorld(factory, factory.CreateClient());
    }

    public async Task<Participant> AdminAsync(CancellationToken cancellationToken)
    {
        var token = await AdministrationApi.AdminTokenAsync(Client, cancellationToken);
        var userId = await AdministrationApi.AdminUserIdAsync(Client, cancellationToken);

        return new Participant(userId, null, token, TestConfiguration.AdminEmail);
    }

    public async Task<Participant> DispatcherAsync(
        string adminToken,
        CancellationToken cancellationToken,
        string firstName = "Ігор",
        string lastName = "Ковальчук")
    {
        var (userId, email) = await AdministrationApi.CreateDispatcherAsync(
            Client, adminToken, cancellationToken, firstName, lastName);

        var token = await AdministrationApi.SignInAsync(
            Client, email, AdministrationApi.Password, cancellationToken);

        return new Participant(userId, null, token, email);
    }

    public async Task<Participant> ClientAsync(CancellationToken cancellationToken)
    {
        var (userId, email) = await AdministrationApi.RegisterClientAsync(Client, cancellationToken);

        var token = await AdministrationApi.SignInAsync(
            Client, email, AdministrationApi.Password, cancellationToken);

        return new Participant(userId, null, token, email);
    }

    public async Task<Participant> DriverAsync(
        CancellationToken cancellationToken,
        string firstName = "Петро",
        string lastName = "Шевченко")
    {
        var email = AdministrationApi.UniqueEmail();

        int userId;
        int driverId;

        await using (var unitOfWork = await Factory.Database.UnitOfWorkFactory.CreateAsync(cancellationToken))
        {
            await unitOfWork.Users.EnsureRoleAsync(UserRole.Driver, cancellationToken);

            var account = await unitOfWork.Users.CreateAsync(
                new NewUserAccount(firstName, lastName, email),
                AdministrationApi.Password,
                UserRole.Driver,
                cancellationToken);

            var driver = new Driver
            {
                UserId = account.Id,
                LicenseNumber = Guid.NewGuid().ToString("N")[..10],
            };

            unitOfWork.Drivers.Add(driver);

            await unitOfWork.CommitAsync(cancellationToken);

            userId = account.Id.Value;
            driverId = driver.Id.Value;
        }

        var token = await AdministrationApi.SignInAsync(
            Client, email, AdministrationApi.Password, cancellationToken);

        return new Participant(userId, driverId, token, email);
    }

    public async Task PutOnDutyWithAVehicleAsync(
        int driverId,
        string model,
        string licensePlate,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        await using var context = await Factory.Database.CreateContextAsync(cancellationToken);

        var vehicle = new Vehicle
        {
            Model = model,
            LicensePlate = licensePlate,
            CapacityKg = 1200m,
        };

        context.Vehicles.Add(vehicle);
        await context.SaveChangesAsync(cancellationToken);

        var driver = await context.Drivers.SingleAsync(
            row => row.Id == new DriverId(driverId), cancellationToken);

        driver.VehicleId = vehicle.Id;

        context.Shifts.Add(new Shift
        {
            DriverId = new DriverId(driverId),
            StartedAt = startedAt,
        });

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> SeedMessageAsync(
        int driverId,
        int? senderUserId,
        string text,
        DateTimeOffset sentAt,
        CancellationToken cancellationToken)
    {
        await using var context = await Factory.Database.CreateContextAsync(cancellationToken);

        var message = new Message
        {
            DriverId = new DriverId(driverId),
            SenderUserId = senderUserId is { } sender ? new UserId(sender) : null,
            Text = text,
            SentAt = sentAt,
        };

        context.Messages.Add(message);
        await context.SaveChangesAsync(cancellationToken);

        return message.Id;
    }

    public async Task<HubConnection> ConnectAsync(Participant caller, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);

        var connection = Build(caller.Token);

        await connection.StartAsync(cancellationToken);

        return connection;
    }

    public async Task<HubConnection> ConnectWithCookieAsync(
        Participant caller,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);

        var cookie = await ProofApi.CookieAsync(
            Factory, caller.Email, AdministrationApi.Password, cancellationToken);

        var connection = Build(token: null, cookie: cookie);

        await connection.StartAsync(cancellationToken);

        return connection;
    }

    // Long polling: TestServer has no socket to upgrade. The protocol needs the server's typed-id converters.
    public HubConnection Build(string? token, string? cookie = null)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(Factory.Server.BaseAddress, "hubs/chat"), options =>
            {
                options.HttpMessageHandlerFactory = _ => Factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;

                if (token is not null)
                {
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                }

                if (cookie is not null)
                {
                    // A raw header, so the handler sees exactly the one cookie a browser would send.
                    options.Headers["Cookie"] = cookie;
                }
            })
            .AddJsonProtocol(options =>
            {
                WireJson.AddTypedIds(options.PayloadSerializerOptions);
            })
            .Build();

        _connections.Add(connection);

        return connection;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var connection in _connections)
        {
            await connection.DisposeAsync();
        }

        Client.Dispose();

        await Factory.DisposeAsync();
    }
}
