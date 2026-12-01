using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Accounts;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Application.Deliveries.SideEffects;
using DriveTrack.Application.Notifications;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Email;
using DriveTrack.Infrastructure.Geocoding;
using DriveTrack.Infrastructure.Identity;
using DriveTrack.Infrastructure.Objects;
using DriveTrack.Infrastructure.Persistence;
using DriveTrack.Infrastructure.SideEffects;
using DriveTrack.Integration.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DriveTrack.Integration.Tests.Configuration;

public class InfrastructureRegistrationTests
{
    private const string ValidConnectionString =
        "Host=localhost;Port=5432;Database=drivetrack;Username=drivetrack;Password=irrelevant";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_or_blank_connection_string_throws_naming_the_variable(string? value)
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(
                BuildConfiguration(value),
                new TestHostEnvironment { EnvironmentName = Environments.Production }));

        Assert.Contains("ConnectionStrings:Default", exception.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionStrings__Default", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Development_environment_enables_sensitive_data_logging_and_detailed_errors()
    {
        using var context = CreateContext(Environments.Development);

        var options = context.GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>();

        Assert.NotNull(options);
        Assert.True(options.IsSensitiveDataLoggingEnabled);
        Assert.True(options.DetailedErrorsEnabled);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Coursework")]
    public void Non_development_environment_disables_sensitive_data_logging_and_detailed_errors(
        string environmentName)
    {
        using var context = CreateContext(environmentName);

        var options = context.GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>();

        Assert.NotNull(options);
        Assert.False(options.IsSensitiveDataLoggingEnabled);
        Assert.False(options.DetailedErrorsEnabled);
    }

    private static AppDbContext CreateContext(string environmentName)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(
            BuildConfiguration(ValidConnectionString),
            new TestHostEnvironment { EnvironmentName = environmentName });

        var provider = services.BuildServiceProvider();

        return provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();
    }


    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("too-short")]
    public void Missing_blank_or_short_signing_key_throws_naming_the_variable(string? signingKey)
    {
        // A signing key with a committed fallback is one everyone knows, so its absence aborts startup.
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(
                BuildConfiguration(ValidConnectionString, signingKey),
                new TestHostEnvironment()));

        Assert.Contains("Jwt:SigningKey", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Jwt__SigningKey", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sixty")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1.5")]
    public void A_lifetime_that_is_not_a_positive_whole_number_throws_naming_the_variable(string lifetime)
    {
        // An old .env forwards the empty string, which overrides the default and fails the binder opaquely later.
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration["Jwt:LifetimeMinutes"] = lifetime;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(configuration, new TestHostEnvironment()));

        Assert.Contains("Jwt:LifetimeMinutes", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Jwt__LifetimeMinutes", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_absent_lifetime_takes_the_default_rather_than_failing()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // Removed, not nulled: nulling through the indexer leaves the key present and blank.
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = ValidConnectionString;
        values.Remove(JwtOptions.LifetimeMinutesConfigurationKey);

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        services.AddInfrastructure(configuration, new TestHostEnvironment());

        var options = services.BuildServiceProvider()
            .GetRequiredService<IOptions<JwtOptions>>()
            .Value;

        Assert.True(options.LifetimeMinutes > 0);
    }

    [Fact]
    public void Identity_cannot_be_reached_outside_a_unit_of_work()
    {
        // UserManager must not resolve: it would be a second, non-transactional way to write a user.
        var provider = BuildProvider();

        Assert.Null(provider.GetService<AppDbContext>());
        Assert.Null(provider.GetService<IUserStore<ApplicationUser>>());
        Assert.Null(provider.GetService<IRoleStore<IdentityRole<int>>>());
        Assert.Null(provider.GetService<UserManager<ApplicationUser>>());
        Assert.Null(provider.GetService<RoleManager<IdentityRole<int>>>());
    }

    [Fact]
    public void Identitys_own_services_are_still_registered()
    {
        using var scope = BuildProvider().CreateScope();
        var services = scope.ServiceProvider;

        Assert.NotNull(services.GetService<IPasswordHasher<ApplicationUser>>());
        Assert.NotNull(services.GetService<ILookupNormalizer>());
        Assert.NotNull(services.GetService<IdentityErrorDescriber>());
        Assert.NotEmpty(services.GetServices<IUserValidator<ApplicationUser>>());
        Assert.NotEmpty(services.GetServices<IPasswordValidator<ApplicationUser>>());
    }

    [Fact]
    public void The_guard_the_account_capability_and_the_token_issuer_are_registered()
    {
        using var scope = BuildProvider().CreateScope();
        var services = scope.ServiceProvider;

        Assert.NotNull(services.GetService<IAccessTokenIssuer>());
        Assert.NotNull(services.GetService<ScopedIdentityFactory>());
        Assert.NotNull(services.GetService<IdentitySeeder>());

        // Asserted as registrations: both need ICurrentUser, which only an adapter can supply.
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        registrations.AddInfrastructure(BuildConfiguration(ValidConnectionString), new TestHostEnvironment());

        Assert.Contains(
            registrations,
            descriptor => descriptor.ServiceType == typeof(IAccessGuard)
                && descriptor.ImplementationType == typeof(AccessGuard));
        Assert.Contains(registrations, descriptor => descriptor.ServiceType == typeof(IUserService));
    }

    [Fact]
    public void The_two_outbound_ports_and_the_queue_that_runs_them_are_registered()
    {
        // All four pieces must be registered, or delivery writes queue work that nothing performs.
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        registrations.AddInfrastructure(BuildConfiguration(ValidConnectionString), new TestHostEnvironment());

        // Singleton: the pacing gate is instance state, so a scoped geocoder would be one gate per scope.
        Assert.Contains(
            registrations,
            descriptor => descriptor.ServiceType == typeof(IGeocoder)
                && descriptor.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(registrations, descriptor => descriptor.ServiceType == typeof(IEmailSender));
        Assert.Contains(
            registrations,
            descriptor => descriptor.ServiceType == typeof(IDeliverySideEffectRunner));
        Assert.Contains(
            registrations,
            descriptor => descriptor.ServiceType == typeof(IDeliverySideEffects));
        Assert.Contains(
            registrations,
            descriptor => descriptor.ServiceType == typeof(IHostedService)
                && descriptor.ImplementationType == typeof(DeliverySideEffectWorker));
        Assert.Contains(
            registrations,
            descriptor => descriptor.ServiceType == typeof(INotificationLogService));
    }

    [Fact]
    public void The_queue_the_worker_drains_is_the_queue_the_delivery_service_fills()
    {
        // Two registrations would be two queues, and every side effect would be silently dropped.
        var provider = BuildProvider();

        Assert.Same(
            provider.GetRequiredService<DeliverySideEffectQueue>(),
            provider.GetRequiredService<IDeliverySideEffects>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ten")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1.5")]
    public void A_geocoder_timeout_that_is_not_a_positive_whole_number_throws_naming_the_variable(
        string timeout)
    {
        // An old .env forwards the empty string, which would fail the binder inside a background job.
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration[GeocoderOptions.TimeoutSecondsConfigurationKey] = timeout;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(configuration, new TestHostEnvironment()));

        Assert.Contains("Geocoder:TimeoutSeconds", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Geocoder__TimeoutSeconds", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("often")]
    [InlineData("-1")]
    [InlineData("1.5")]
    public void A_geocoder_pacing_interval_that_is_not_a_whole_number_throws_naming_the_variable(
        string interval)
    {
        // Zero is valid here (it turns pacing off for a self-hosted Nominatim), so it is not in the theory.
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration[GeocoderOptions.MinimumRequestIntervalMillisecondsConfigurationKey] = interval;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(configuration, new TestHostEnvironment()));

        Assert.Contains(
            "Geocoder:MinimumRequestIntervalMilliseconds",
            exception.Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "Geocoder__MinimumRequestIntervalMilliseconds",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_geocoder_pacing_interval_of_zero_is_accepted_as_pacing_turned_off()
    {
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration[GeocoderOptions.MinimumRequestIntervalMillisecondsConfigurationKey] = "0";

        services.AddInfrastructure(configuration, new TestHostEnvironment());

        using var provider = services.BuildServiceProvider();

        Assert.Equal(
            0,
            provider.GetRequiredService<IOptions<GeocoderOptions>>()
                .Value.MinimumRequestIntervalMilliseconds);
    }

    [Theory]
    [InlineData("Geocoder__MinimumRequestIntervalMilliseconds")]
    [InlineData("Geocoder__TimeoutSeconds")]
    [InlineData("Jwt__LifetimeMinutes")]
    [InlineData("Smtp__Port")]
    [InlineData("Smtp__UseStartTls")]
    public void Compose_and_env_example_ship_a_value_the_check_accepts(string key)
    {
        // Nothing else reads the compose and .env.example lines, so a refused spelling would break every
        // docker compose up with the suite green.
        Assert.Contains(key, ComposeStack.Dev.EnvironmentKeysOf("app"), StringComparer.Ordinal);

        // Defaulted rather than forwarded bare: compose substitutes an unset variable with "", which these keys refuse.
        var forwarded = ComposeStack.Dev.EnvironmentValueOf("app", key);

        var prefix = "${" + key + ":-";

        Assert.True(
            forwarded.StartsWith(prefix, StringComparison.Ordinal) && forwarded.EndsWith('}'),
            $"compose.dev.yaml forwards '{key}' as '{forwarded}', which supplies no default. It "
                + $"has to read '{prefix}<value>}}': a bare reference to an unset variable forwards the "
                + "empty string, and a blank value is one the app refuses to start on.");

        foreach (var shipped in new[] { forwarded[prefix.Length..^1], ComposeStack.EnvExample(key) })
        {
            using var provider = ProviderWith(key, shipped);

            _ = provider.GetRequiredService<IOptions<JwtOptions>>().Value;
            _ = provider.GetRequiredService<IOptions<SmtpOptions>>().Value;
            _ = provider.GetRequiredService<IOptions<GeocoderOptions>>().Value;
        }
    }

    [Fact]
    public void The_shipped_pacing_interval_paces()
    {
        // Zero is accepted too, but shipping it would turn pacing off for every deployment.
        const string key = "Geocoder__MinimumRequestIntervalMilliseconds";

        var forwarded = ComposeStack.Dev.EnvironmentValueOf("app", key);
        var composeDefault = forwarded[("${" + key + ":-").Length..^1];

        foreach (var shipped in new[] { composeDefault, ComposeStack.EnvExample(key) })
        {
            using var provider = ProviderWith(key, shipped);

            Assert.True(
                provider.GetRequiredService<IOptions<GeocoderOptions>>()
                    .Value.MinimumRequestIntervalMilliseconds > 0,
                $"'{shipped}' is shipped as the pacing interval, which paces nothing.");
        }
    }

    [Fact]
    public void Compose_pins_the_app_to_the_Development_environment()
    {
        // Pinned: Program.cs's dev-only asset headers key on it, and a server .env would otherwise switch them off.
        Assert.Equal(
            "Development",
            ComposeStack.Dev.EnvironmentValueOf("app", "ASPNETCORE_ENVIRONMENT"));
    }

    [Fact]
    public void Compose_ships_a_mail_catcher_the_env_example_points_at()
    {
        // Inside the app container localhost is the app itself, so the template names the compose service.
        const string service = "mail";

        var image = ComposeStack.Dev.ImageOf(service);

        Assert.StartsWith("axllent/mailpit:v", image, StringComparison.Ordinal);
        Assert.Matches(@":v\d+\.\d+\.\d+$", image);

        Assert.Equal(service, ComposeStack.EnvExample("Smtp__Host"));
        Assert.True(
            ComposeStack.Dev.DependenciesOf("app").ContainsKey(service),
            $"The app does not depend on '{service}', so it can start before the relay it sends to.");

        var port = ComposeStack.EnvExample("Smtp__Port");

        Assert.Equal(
            "${Smtp__Port:-" + port + "}",
            ComposeStack.Dev.EnvironmentValueOf("app", "Smtp__Port"));

        // Loopback only: an open relay must not face the host's network.
        var ports = ComposeStack.Dev.PortsOf(service);

        Assert.All(ports, mapping => Assert.StartsWith("127.0.0.1:", mapping, StringComparison.Ordinal));
        Assert.Contains(ports, mapping => mapping.EndsWith(":" + port, StringComparison.Ordinal));
        Assert.Contains(ports, mapping => mapping.EndsWith(":8025", StringComparison.Ordinal));
    }

    private static ServiceProvider ProviderWith(string environmentKey, string value)
    {
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration[environmentKey.Replace("__", ":", StringComparison.Ordinal)] = value;

        services.AddInfrastructure(configuration, new TestHostEnvironment());

        return services.BuildServiceProvider();
    }

    [Theory]
    [InlineData("")]
    [InlineData("smtp")]
    [InlineData("0")]
    public void An_unusable_mail_port_throws_naming_the_variable(string port)
    {
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration[SmtpOptions.PortConfigurationKey] = port;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(configuration, new TestHostEnvironment()));

        Assert.Contains("Smtp:Port", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Smtp__Port", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("yes")]
    public void An_unusable_tls_switch_throws_naming_the_variable(string useStartTls)
    {
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration[SmtpOptions.UseStartTlsConfigurationKey] = useStartTls;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(configuration, new TestHostEnvironment()));

        Assert.Contains("Smtp:UseStartTls", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Smtp__UseStartTls", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unconfigured_relay_refuses_the_send_rather_than_reporting_success()
    {
        // With no relay configured the transport must throw, or the runner would record Sent for mail never sent.
        var cancellationToken = TestContext.Current.CancellationToken;

        var sender = BuildProvider().GetRequiredService<IEmailSender>();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync(
                new EmailMessage("olena@drivetrack.test", "Тема", "Текст"),
                cancellationToken));

        Assert.Contains("Smtp__Host", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("objects:3900")]
    [InlineData("ftp://objects:3900")]
    public void An_object_store_endpoint_that_is_not_an_absolute_url_throws_naming_the_variable(
        string serviceUrl)
    {
        // A blank endpoint would make the SDK resolve an Amazon one.
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration[ObjectStoreOptions.ServiceUrlConfigurationKey] = serviceUrl;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(configuration, new TestHostEnvironment()));

        Assert.Contains("ObjectStore:ServiceUrl", exception.Message, StringComparison.Ordinal);
        Assert.Contains("ObjectStore__ServiceUrl", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ObjectStoreOptions.BucketConfigurationKey, null)]
    [InlineData(ObjectStoreOptions.BucketConfigurationKey, "   ")]
    [InlineData(ObjectStoreOptions.AccessKeyConfigurationKey, null)]
    [InlineData(ObjectStoreOptions.AccessKeyConfigurationKey, "   ")]
    [InlineData(ObjectStoreOptions.SecretKeyConfigurationKey, null)]
    [InlineData(ObjectStoreOptions.SecretKeyConfigurationKey, "   ")]
    public void An_object_store_with_an_endpoint_but_no_bucket_or_key_throws_naming_the_variable(
        string key,
        string? value)
    {
        // A valid ServiceUrl alone passes, and the other keys are not read until the first upload.
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(ValidConnectionString);
        configuration[ObjectStoreOptions.ServiceUrlConfigurationKey] = "http://objects:3900";

        // Fully configured first, so the key under test is the only thing wrong.
        configuration[ObjectStoreOptions.BucketConfigurationKey] = "drivetrack-proofs";
        configuration[ObjectStoreOptions.AccessKeyConfigurationKey] = "GK0123456789abcdef01234567";
        configuration[ObjectStoreOptions.SecretKeyConfigurationKey] = new string('0', 64);

        configuration[key] = value;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddInfrastructure(configuration, new TestHostEnvironment()));

        Assert.Contains(key, exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            key.Replace(":", "__", StringComparison.Ordinal),
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_object_store_port_and_the_proof_capability_are_registered()
    {
        // The port is a singleton because the S3 client pools connections; the capability is scoped because its guard reads the caller.
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        registrations.AddInfrastructure(BuildConfiguration(ValidConnectionString), new TestHostEnvironment());

        Assert.Contains(
            registrations,
            descriptor => descriptor.ServiceType == typeof(IAssetStore)
                && descriptor.Lifetime == ServiceLifetime.Singleton);

        Assert.Contains(
            registrations,
            descriptor => descriptor.ServiceType == typeof(IProofOfDeliveryService)
                && descriptor.Lifetime == ServiceLifetime.Scoped);
    }

    [Fact]
    public void An_object_store_region_defaults_to_the_one_Garage_signs_for()
    {
        // SigV4 signs over the region, so an AWS default against Garage would be refused confusingly.
        var options = BuildProvider().GetRequiredService<IOptions<ObjectStoreOptions>>().Value;

        Assert.Equal("garage", options.Region);

        Assert.Equal(string.Empty, options.ServiceUrl);
    }

    [Fact]
    public void An_unconfigured_geocoder_starts_and_asks_nobody_anything()
    {
        // No committed defaults, or every unconfigured host would call somebody else's public service.
        var provider = BuildProvider();

        var options = provider.GetRequiredService<IOptions<GeocoderOptions>>().Value;

        Assert.Equal(string.Empty, options.Endpoint);
        Assert.Equal(string.Empty, options.SearchEndpoint);
        Assert.True(options.TimeoutSeconds > 0);
        Assert.False(string.IsNullOrWhiteSpace(options.UserAgent));

        // Zero is valid for this key, so a default changed to it would silently disable pacing everywhere.
        Assert.True(options.MinimumRequestIntervalMilliseconds > 0);
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(BuildConfiguration(ValidConnectionString));
        services.AddInfrastructure(BuildConfiguration(ValidConnectionString), new TestHostEnvironment());

        return services.BuildServiceProvider();
    }

    private static IConfiguration BuildConfiguration(
        string? connectionString,
        string? signingKey = TestConfiguration.JwtSigningKey)
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = connectionString;
        values["Jwt:SigningKey"] = signingKey;

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
