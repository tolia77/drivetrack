using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Chat;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Support;

[assembly: AssemblyFixture(typeof(DriveTrack.Integration.Tests.Authorization.AuthorizationWorldFixture))]

namespace DriveTrack.Integration.Tests.Authorization;

/// <summary>
/// One host and cast shared by the namespace. Nothing here may write: the row-count snapshot test
/// is only stable because every other suite in this namespace is read-only.
/// </summary>
internal sealed class AuthorizationWorld : IAsyncDisposable
{
    /// <summary>Single-row methods load, guard, then 404, so an allowed role reaches a 404, never a write.</summary>
    public const int MissingId = 999_999;

    public const string DriverAFirstName = "Оверко";

    public const string DriverALastName = "Нездоланний";

    public const string ClientAFirstName = "Ярина";

    public const string ClientALastName = "Голуб";

    public const string ClientAPhone = "+380671112233";

    public const string ProofRecipientName = "Панас Одержувач";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static AuthorizationWorld? _instance;

    private AuthorizationWorld(ApiFactory factory, HttpClient client)
    {
        Factory = factory;
        Client = client;
    }

    public ApiFactory Factory { get; }

    public HttpClient Client { get; }

    public string AdminToken { get; private init; } = string.Empty;

    public string DispatcherToken { get; private init; } = string.Empty;

    public string DispatcherEmail { get; private init; } = string.Empty;

    public DeliveryApi.DriverCaller DriverA { get; private init; } = null!;

    public DeliveryApi.DriverCaller DriverB { get; private init; } = null!;

    public DeliveryApi.ClientCaller ClientA { get; private init; } = null!;

    public DeliveryApi.ClientCaller ClientB { get; private init; } = null!;

    /// <summary>The user row id (what <c>RequireSelf</c> compares), not the client row id.</summary>
    public int ClientAUserId { get; private init; }

    public int VehicleId { get; private init; }

    public int DeliveryId { get; private init; }

    public int ShiftId { get; private init; }

    public int ReviewId { get; private init; }

    public int ProofAssetId { get; private init; }

    public int MessageId { get; private init; }

    public string AdminCookie { get; private init; } = string.Empty;

    public string DispatcherCookie { get; private init; } = string.Empty;

    public string DriverACookie { get; private init; } = string.Empty;

    public string ClientACookie { get; private init; } = string.Empty;

    public static string DriverAName => DriverAFirstName + " " + DriverALastName;

    /// <summary>A static, not an assembly fixture: the design-token gate's filtered run must not build a world.</summary>
    public static async Task<AuthorizationWorld> InstanceAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        // Volatile: this read is outside the gate.
        if (Volatile.Read(ref _instance) is { } built)
        {
            return built;
        }

        await Gate.WaitAsync(cancellationToken);

        try
        {
            // Not the caller's token: the world is shared, so one test timing out must not abort the build.
            return _instance ??= await CreateAsync(connectionString, CancellationToken.None);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async ValueTask ShutdownAsync()
    {
        // Under the gate, so a racing build cannot publish an instance nobody disposes.
        await Gate.WaitAsync();

        try
        {
            var built = _instance;
            _instance = null;

            if (built is not null)
            {
                await built.DisposeAsync();
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    public string TokenFor(UserRole role) => role switch
    {
        UserRole.Admin => AdminToken,
        UserRole.Dispatcher => DispatcherToken,
        UserRole.Driver => DriverA.Token,
        UserRole.Client => ClientA.Token,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "No caller of that role is seeded."),
    };

    public string CookieFor(UserRole role) => role switch
    {
        UserRole.Admin => AdminCookie,
        UserRole.Dispatcher => DispatcherCookie,
        UserRole.Driver => DriverACookie,
        UserRole.Client => ClientACookie,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "No caller of that role is seeded."),
    };

    public Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        string? token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return Client.SendAsync(request, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, long>> RowCountsAsync(CancellationToken cancellationToken)
    {
        var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);

        await using var connection = await Factory.Database.OpenConnectionAsync(cancellationToken);

        var tables = new List<string>();

        await using (var listing = connection.CreateCommand())
        {
            // Partitioned and foreign tables too; the migration history is excluded.
            listing.CommandText = """
                SELECT c.relname
                FROM pg_catalog.pg_class c
                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                WHERE c.relkind IN ('r', 'p', 'f')
                  AND n.nspname = 'public'
                  AND c.relname <> '__EFMigrationsHistory'
                ORDER BY c.relname
                """;

            await using var reader = await listing.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                tables.Add(reader.GetString(0));
            }
        }

        foreach (var table in tables)
        {
            await using var counting = connection.CreateCommand();

            // Schema-qualified to match the listing, and quoted for mixed-case names.
            counting.CommandText = "SELECT COUNT(*) FROM \"public\".\"" + table + "\"";

            counts[table] = Convert.ToInt64(
                await counting.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);
        }

        return counts;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();

        await Factory.DisposeAsync();
    }

    private static async Task<AuthorizationWorld> CreateAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        var factory = await FleetApi.CreateAsync(
            connectionString,
            cancellationToken,
            OutboundPorts.Replace(new FakeGeocoder(), new FakeEmailSender(), new FakeAssetStore()));

        var client = factory.CreateClient();

        try
        {
            return await SeedAsync(factory, client, cancellationToken);
        }
        catch
        {
            // _instance stays null on failure, so dispose here or the host leaks for the whole run.
            client.Dispose();

            await factory.DisposeAsync();

            throw;
        }
    }

    private static async Task<AuthorizationWorld> SeedAsync(
        ApiFactory factory,
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var adminToken = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var (dispatcherEmail, dispatcherToken) = await DispatcherAsync(factory, client, cancellationToken);

        var vehicleId = await DeliveryApi.VehicleAsync(client, dispatcherToken, 1_200m, cancellationToken);

        var driverA = await DriverAsync(
            client, dispatcherToken, vehicleId, DriverAFirstName, DriverALastName, cancellationToken);
        var driverB = await DriverAsync(
            client, dispatcherToken, vehicleId: null, "Панько", "Другий", cancellationToken);

        var (clientA, clientAUserId) = await ClientAsync(
            client, dispatcherToken, ClientAFirstName, ClientALastName, ClientAPhone, cancellationToken);
        var (clientB, _) = await ClientAsync(
            client, dispatcherToken, "Мотря", "Друга", "+380445556677", cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcherToken,
            DeliveryApi.NewDelivery(driverId: driverA.DriverId, clientId: clientA.ClientId),
            cancellationToken);

        var proofAssetId = await CaptureProofAsync(client, driverA.Token, deliveryId, cancellationToken);

        await AdvanceAsync(client, driverA.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken);
        await AdvanceAsync(
            client, driverA.Token, deliveryId, DeliveryStatus.Delivered, cancellationToken, "вручено");

        var reviewId = await ReviewApiWriteAsync(client, clientA.Token, deliveryId, cancellationToken);
        var shiftId = await ShiftApi.StartedAsync(
            client, dispatcherToken, driverA.DriverId, cancellationToken);
        var messageId = await SeedMessageAsync(factory, driverA.DriverId, cancellationToken);

        // Drain first, so a late notification row cannot disturb the row-count snapshot.
        await OutboundPorts.DrainAsync(factory, cancellationToken);

        return new AuthorizationWorld(factory, client)
        {
            AdminToken = adminToken,
            DispatcherToken = dispatcherToken,
            DispatcherEmail = dispatcherEmail,
            DriverA = driverA,
            DriverB = driverB,
            ClientA = clientA,
            ClientB = clientB,
            ClientAUserId = clientAUserId,
            VehicleId = vehicleId,
            DeliveryId = deliveryId,
            ShiftId = shiftId,
            ReviewId = reviewId,
            ProofAssetId = proofAssetId,
            MessageId = messageId,
            AdminCookie = await ProofApi.CookieAsync(
                factory, TestConfiguration.AdminEmail, TestConfiguration.AdminPassword, cancellationToken),
            DispatcherCookie = await ProofApi.CookieAsync(
                factory, dispatcherEmail, FleetApi.Password, cancellationToken),
            DriverACookie = await ProofApi.CookieAsync(
                factory, driverA.Email, FleetApi.Password, cancellationToken),
            ClientACookie = await ProofApi.CookieAsync(
                factory, clientA.Email, FleetApi.Password, cancellationToken),
        };
    }

    private static async Task<(string Email, string Token)> DispatcherAsync(
        ApiFactory factory,
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var email = FleetApi.UniqueEmail();

        await using (var unitOfWork = await factory.Database.UnitOfWorkFactory
                         .CreateAsync(cancellationToken))
        {
            await unitOfWork.Users.CreateAsync(
                new NewUserAccount("Ігор", "Диспетчерський", email),
                FleetApi.Password,
                UserRole.Dispatcher,
                cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
        }

        return (email, await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken));
    }

    /// <summary>Through the endpoint: a Driver account with no driver row would be refused for the wrong reason.</summary>
    private static async Task<DeliveryApi.DriverCaller> DriverAsync(
        HttpClient client,
        string dispatcherToken,
        int? vehicleId,
        string firstName,
        string lastName,
        CancellationToken cancellationToken)
    {
        var email = FleetApi.UniqueEmail();

        int driverId;

        using (var created = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/drivers",
                   dispatcherToken,
                   new
                   {
                       firstName,
                       lastName,
                       email,
                       password = FleetApi.Password,
                       licenseNumber = Guid.NewGuid().ToString("N")[..10],
                       vehicleId,
                   },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            driverId = (await FleetApi.DataAsync(created, cancellationToken))
                .GetProperty("id")
                .GetInt32();
        }

        var token = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        return new DeliveryApi.DriverCaller(driverId, token, email);
    }

    private static async Task<(DeliveryApi.ClientCaller Caller, int UserId)> ClientAsync(
        HttpClient client,
        string dispatcherToken,
        string firstName,
        string lastName,
        string phoneNumber,
        CancellationToken cancellationToken)
    {
        var email = FleetApi.UniqueEmail();

        using (var registration = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/auth/register",
                   token: null,
                   new
                   {
                       firstName,
                       lastName,
                       email,
                       phoneNumber,
                       password = FleetApi.Password,
                       passwordConfirmation = FleetApi.Password,
                   },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        }

        var token = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        using var roster = await FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/clients", dispatcherToken, body: null, cancellationToken);

        var row = (await FleetApi.ItemsAsync(roster, cancellationToken))
            .EnumerateArray()
            .Single(candidate => candidate.GetProperty("email").GetString() == email);

        return (
            new DeliveryApi.ClientCaller(row.GetProperty("clientId").GetInt32(), token, email),
            row.GetProperty("userId").GetInt32());
    }

    private static async Task<int> CaptureProofAsync(
        HttpClient client,
        string driverToken,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        using var captured = await ProofApi.CaptureAsync(
            client,
            driverToken,
            deliveryId,
            cancellationToken,
            recipientName: ProofRecipientName,
            signature: ProofApi.Png);

        Assert.Equal(HttpStatusCode.OK, captured.StatusCode);

        return (await FleetApi.DataAsync(captured, cancellationToken))
            .GetProperty("assets")
            .EnumerateArray()
            .First(asset => asset.GetProperty("kind").GetString() == "Signature")
            .GetProperty("id")
            .GetInt32();
    }

    private static async Task AdvanceAsync(
        HttpClient client,
        string driverToken,
        int deliveryId,
        DeliveryStatus status,
        CancellationToken cancellationToken,
        string? note = null)
    {
        using var response = await DeliveryApi.ChangeStatusAsync(
            client, driverToken, deliveryId, status, cancellationToken, note);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<int> ReviewApiWriteAsync(
        HttpClient client,
        string clientToken,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/reviews",
            clientToken,
            new { deliveryId, rating = 5, text = "усе вчасно" },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetProperty("id").GetInt32();
    }

    private static async Task<int> SeedMessageAsync(
        ApiFactory factory,
        int driverId,
        CancellationToken cancellationToken)
    {
        await using var context = await factory.Database.CreateContextAsync(cancellationToken);

        var message = new Message
        {
            DriverId = new DriverId(driverId),
            SenderUserId = null,
            Text = "рядок історії, який ніхто сторонній не побачить",
            SentAt = new DateTimeOffset(2026, 9, 13, 9, 0, 0, TimeSpan.Zero),
        };

        context.Messages.Add(message);

        await context.SaveChangesAsync(cancellationToken);

        return message.Id;
    }
}

public sealed class AuthorizationWorldFixture : IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => AuthorizationWorld.ShutdownAsync();
}
