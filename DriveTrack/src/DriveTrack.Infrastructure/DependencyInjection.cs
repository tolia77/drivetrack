using System.Globalization;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Chat;
using DriveTrack.Application.Dashboard;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Application.Deliveries.SideEffects;
using DriveTrack.Application.Drivers;
using DriveTrack.Application.Notifications;
using DriveTrack.Application.Reviews;
using DriveTrack.Application.Shifts;
using DriveTrack.Application.Vehicles;
using DriveTrack.Infrastructure.Email;
using DriveTrack.Infrastructure.Geocoding;
using DriveTrack.Infrastructure.Identity;
using DriveTrack.Infrastructure.Objects;
using DriveTrack.Infrastructure.Persistence;
using DriveTrack.Infrastructure.SideEffects;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DriveTrack.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringKey = "ConnectionStrings:Default";

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var connectionString = configuration[ConnectionStringKey];

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Configuration value '{ConnectionStringKey}' is missing or blank. " +
                "Set the 'ConnectionStrings__Default' environment variable " +
                "(see .env.example) before starting the application.");
        }

        var isDevelopment = environment.IsDevelopment();

        services.AddPooledDbContextFactory<AppDbContext>(options =>
        {
            options.UseNpgsql(connectionString);
            options.EnableSensitiveDataLogging(isDevelopment);
            options.EnableDetailedErrors(isDevelopment);
        });

        // The pooled factory also registers a scoped context; on a Blazor circuit that would live for
        // hours, serve stale reads and throw on concurrent renders, so it is removed.
        services.RemoveAll<AppDbContext>();

        services.AddSingleton<DatabaseMigrator>();

        services.AddSingleton<IUnitOfWorkFactory, UnitOfWorkFactory>();

        // TryAdd so a fake clock registered earlier by a test is kept.
        services.TryAddSingleton(TimeProvider.System);

        AddIdentity(services);
        AddAuthorizationAndAccounts(services, configuration);
        AddSideEffects(services, configuration);
        AddObjectStore(services, configuration);

        return services;
    }

    private static void AddIdentity(IServiceCollection services)
    {
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                // The schema backstop is the unique user_name_index (UserName is the email).
                options.User.RequireUniqueEmail = true;

                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
            })
            .AddRoles<IdentityRole<int>>()
            .AddEntityFrameworkStores<AppDbContext>();

        // AddIdentityCore, not AddIdentity, so Identity's cookie scheme does not take over. Stores and
        // managers are removed so UserManager can never write outside a unit of work.
        services.RemoveAll<IUserStore<ApplicationUser>>();
        services.RemoveAll<IRoleStore<IdentityRole<int>>>();
        services.RemoveAll<UserManager<ApplicationUser>>();
        services.RemoveAll<RoleManager<IdentityRole<int>>>();

        // Depends on the removed manager; left in, it fails scope validation at startup in Development.
        services.RemoveAll<IUserClaimsPrincipalFactory<ApplicationUser>>();

        services.AddSingleton<ScopedIdentityFactory>();
        services.AddSingleton<IdentitySeeder>();
    }

    private static void AddAuthorizationAndAccounts(IServiceCollection services, IConfiguration configuration)
    {
        var signingKey = configuration[JwtOptions.SigningKeyConfigurationKey];

        if (string.IsNullOrWhiteSpace(signingKey)
            || System.Text.Encoding.UTF8.GetByteCount(signingKey) < JwtOptions.MinimumSigningKeyBytes)
        {
            throw new InvalidOperationException(
                $"Configuration value '{JwtOptions.SigningKeyConfigurationKey}' is missing, blank or "
                    + $"shorter than {JwtOptions.MinimumSigningKeyBytes} bytes. Set the "
                    + "'Jwt__SigningKey' environment variable (see .env.example) to at least "
                    + "32 bytes of random material before starting the application.");
        }

        // An empty string (from an old .env) does not fall back to the default; it fails the binder
        // opaquely at the first request, so catch it at startup.
        var lifetime = configuration[JwtOptions.LifetimeMinutesConfigurationKey];

        if (lifetime is not null
            && (!int.TryParse(lifetime, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
                || minutes <= 0))
        {
            throw new InvalidOperationException(
                $"Configuration value '{JwtOptions.LifetimeMinutesConfigurationKey}' is '{lifetime}', "
                    + "which is not a positive whole number of minutes. Set the "
                    + "'Jwt__LifetimeMinutes' environment variable (see .env.example), or remove it "
                    + "to take the default.");
        }

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();

        // ICurrentUser is registered by the web adapter.
        services.AddScoped<IAccessGuard, AccessGuard>();
        services.AddScoped<IUserService, UserService>();

        services.AddScoped<IClientAdministrationService, ClientAdministrationService>();
        services.AddScoped<IDispatcherAdministrationService, DispatcherAdministrationService>();
        services.AddScoped<IVehicleService, VehicleService>();
        services.AddScoped<IDriverService, DriverService>();

        services.AddScoped<IDeliveryService, DeliveryService>();

        services.AddScoped<INotificationLogService, NotificationLogService>();

        services.AddScoped<IProofOfDeliveryService, ProofOfDeliveryService>();

        services.AddScoped<IChatService, ChatService>();

        // Depends on IDeliveryService and is depended on by IDriverService; no cycle.
        services.AddScoped<IReviewService, ReviewService>();

        // IDriverService depends on this one, never the reverse, or the pair would not resolve.
        services.AddScoped<IShiftService, ShiftService>();

        services.AddScoped<IDashboardService, DashboardService>();
    }

    private static void AddObjectStore(IServiceCollection services, IConfiguration configuration)
    {
        RequireAbsoluteUrl(configuration, ObjectStoreOptions.ServiceUrlConfigurationKey);

        // No endpoint means the store is deliberately off, so bucket and keys are not required.
        // With one, blanks must fail here: the SDK would otherwise fail obscurely or fall back to AWS.
        var configured = !string.IsNullOrWhiteSpace(
            configuration[ObjectStoreOptions.ServiceUrlConfigurationKey]);

        if (configured)
        {
            RequireValue(configuration, ObjectStoreOptions.BucketConfigurationKey, "bucket name");
            RequireValue(configuration, ObjectStoreOptions.AccessKeyConfigurationKey, "access key id");
            RequireValue(configuration, ObjectStoreOptions.SecretKeyConfigurationKey, "secret access key");
        }

        services.Configure<ObjectStoreOptions>(
            configuration.GetSection(ObjectStoreOptions.SectionName));

        // Singleton: AmazonS3Client is thread-safe and pools connections.
        services.AddSingleton<IAssetStore, GarageAssetStore>();

        // With no store there is nothing to sweep, and every run would only log the same failure.
        if (!configured)
        {
            return;
        }

        RequireDuration(configuration, ProofAssetSweepOptions.GraceConfigurationKey, allowZero: false);
        RequireDuration(configuration, ProofAssetSweepOptions.IntervalConfigurationKey, allowZero: false);
        RequireDuration(configuration, ProofAssetSweepOptions.FirstRunDelayConfigurationKey, allowZero: true);

        services.Configure<ProofAssetSweepOptions>(
            configuration.GetSection(ProofAssetSweepOptions.SectionName));

        // Runs outside any request scope; the sweeper opens its own unit of work per run.
        services.AddSingleton(provider => IProofAssetSweeper.Create(
            provider.GetRequiredService<IUnitOfWorkFactory>(),
            provider.GetRequiredService<IAssetStore>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddHostedService<ProofAssetSweepWorker>();
    }

    private static void AddSideEffects(IServiceCollection services, IConfiguration configuration)
    {
        RequirePositiveInteger(configuration, GeocoderOptions.TimeoutSecondsConfigurationKey, "seconds");
        RequireNonNegativeInteger(
            configuration,
            GeocoderOptions.MinimumRequestIntervalMillisecondsConfigurationKey,
            "milliseconds");
        RequirePositiveInteger(configuration, SmtpOptions.PortConfigurationKey, "port number");
        RequireBoolean(configuration, SmtpOptions.UseStartTlsConfigurationKey);

        // Blank means geocoding off. Anything else must parse, or every lookup fails silently.
        foreach (var key in new[]
                 {
                     GeocoderOptions.EndpointConfigurationKey,
                     GeocoderOptions.SearchEndpointConfigurationKey,
                 })
        {
            if (!string.IsNullOrWhiteSpace(configuration[key]))
            {
                RequireAbsoluteUrl(configuration, key, "geocoding");
            }
        }

        services.Configure<GeocoderOptions>(configuration.GetSection(GeocoderOptions.SectionName));
        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.SectionName));

        // Bound only after the checks above; HttpClient.Timeout must be known at construction.
        var geocoder = configuration.GetSection(GeocoderOptions.SectionName).Get<GeocoderOptions>()
            ?? new GeocoderOptions();

        // One client per process to avoid socket exhaustion. Not registered as HttpClient, so no other
        // consumer inherits the geocoder's timeout.
        services.AddSingleton<IGeocoder>(provider => new NominatimGeocoder(
            new HttpClient { Timeout = TimeSpan.FromSeconds(geocoder.TimeoutSeconds) },
            provider.GetRequiredService<IOptions<GeocoderOptions>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<NominatimGeocoder>>()));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();

        // Side effects run outside any request scope; the runner opens its own unit of work per job.
        services.AddSingleton<IDeliverySideEffectRunner, DeliverySideEffectRunner>();

        // The interface must resolve to the same instance, or the service and worker get different queues.
        services.AddSingleton<DeliverySideEffectQueue>();
        services.AddSingleton<IDeliverySideEffects>(provider =>
            provider.GetRequiredService<DeliverySideEffectQueue>());

        // Unbound defaults; tests override the per-job deadline.
        services.AddOptions<DeliverySideEffectWorkerOptions>();
        services.AddHostedService<DeliverySideEffectWorker>();
    }

    private static void RequirePositiveInteger(
        IConfiguration configuration,
        string key,
        string unit)
    {
        var value = configuration[key];

        if (value is null)
        {
            return;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || parsed <= 0)
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' is '{value}', which is not a positive whole number of "
                    + $"{unit}. Set the '{EnvironmentSpelling(key)}' environment variable "
                    + "(see .env.example), or remove it to take the default.");
        }
    }

    private static void RequireNonNegativeInteger(
        IConfiguration configuration,
        string key,
        string unit)
    {
        var value = configuration[key];

        if (value is null)
        {
            return;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || parsed < 0)
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' is '{value}', which is not a whole number of {unit} "
                    + $"of zero or more. Set the '{EnvironmentSpelling(key)}' environment variable "
                    + "(see .env.example) to 0 to disable pacing, or remove it to take the default.");
        }
    }

    private static readonly TimeSpan MaximumDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private static void RequireDuration(IConfiguration configuration, string key, bool allowZero)
    {
        var value = configuration[key];

        if (value is null)
        {
            return;
        }

        // The ceiling is Task.Delay's: a longer wait throws inside the worker and stops the host.
        if (!TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var parsed)
            || parsed < TimeSpan.Zero
            || (parsed == TimeSpan.Zero && !allowZero)
            || parsed > MaximumDelay)
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' is '{value}', which is not a "
                    + (allowZero ? "non-negative" : "positive")
                    + $" duration under 49 days, such as 01:00:00. Set the '{EnvironmentSpelling(key)}' "
                    + "environment variable, or remove it to take the default.");
        }
    }

    private static void RequireValue(IConfiguration configuration, string key, string what)
    {
        if (string.IsNullOrWhiteSpace(configuration[key]))
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' is missing or blank, and an object store endpoint is "
                    + $"configured. Set the '{EnvironmentSpelling(key)}' environment variable "
                    + $"(see .env.example) to the {what} the store was provisioned with.");
        }
    }

    private static void RequireAbsoluteUrl(
        IConfiguration configuration,
        string key,
        string unconfigured = "the object store")
    {
        var value = configuration[key];

        if (value is null)
        {
            return;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' is '{value}', which is not an absolute http or https "
                    + $"URL. Set the '{EnvironmentSpelling(key)}' environment variable "
                    + $"(see .env.example), or remove it to leave {unconfigured} unconfigured.");
        }
    }

    private static void RequireBoolean(IConfiguration configuration, string key)
    {
        var value = configuration[key];

        if (value is null)
        {
            return;
        }

        if (!bool.TryParse(value, out _))
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' is '{value}', which is not true or false. Set the "
                    + $"'{EnvironmentSpelling(key)}' environment variable (see .env.example), or "
                    + "remove it to take the default.");
        }
    }

    private static string EnvironmentSpelling(string key) =>
        key.Replace(":", "__", StringComparison.Ordinal);
}
