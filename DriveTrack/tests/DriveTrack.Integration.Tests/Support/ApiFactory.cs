using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Support;

internal sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly TestDatabase _database;
    private readonly bool _useProbeAuthentication;
    private readonly TimeProvider? _clock;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly IReadOnlyDictionary<string, string?>? _settings;

    private ApiFactory(
        TestDatabase database,
        bool useProbeAuthentication,
        TimeProvider? clock,
        Action<IServiceCollection>? configureServices,
        IReadOnlyDictionary<string, string?>? settings)
    {
        _database = database;
        _useProbeAuthentication = useProbeAuthentication;
        _clock = clock;
        _configureServices = configureServices;
        _settings = settings;
    }

    public TestDatabase Database => _database;

    // Creates the database first: Program.cs migrates at startup and aborts without one.
    public static async Task<ApiFactory> CreateAsync(
        string adminConnectionString,
        CancellationToken cancellationToken,
        bool useProbeAuthentication = true,
        TimeProvider? clock = null,
        Action<IServiceCollection>? configureServices = null,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var database = await TestDatabase.CreateAsync(adminConnectionString, cancellationToken);

        return new ApiFactory(database, useProbeAuthentication, clock, configureServices, settings);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseContentRoot(RepositoryLayout.ProjectDirectory("DriveTrack.Web"));

        builder.UseSetting("ConnectionStrings:Default", _database.ConnectionString);

        foreach (var setting in TestConfiguration.Defaults())
        {
            builder.UseSetting(setting.Key, setting.Value);
        }

        if (_settings is not null)
        {
            foreach (var setting in _settings)
            {
                builder.UseSetting(setting.Key, setting.Value);
            }
        }

        builder.ConfigureTestServices(services =>
        {
            if (_clock is not null)
            {
                // Added, not TryAdded: AddInfrastructure TryAdds the system clock, so registering last wins.
                services.AddSingleton(_clock);
            }

            services.AddControllers()
                .ConfigureApplicationPartManager(manager =>
                    manager.ApplicationParts.Add(new AssemblyPart(typeof(ProbeController).Assembly)));

            // Always registered: an endpoint naming a missing policy fails at request time even if never called.
            services.AddAuthorizationBuilder()
                .AddPolicy(
                    ProbeAuthentication.PolicyName,
                    policy => policy.RequireClaim(
                        ProbeAuthentication.ClaimType,
                        ProbeAuthentication.ClaimValue));

            if (_useProbeAuthentication)
            {
                // Registered last, so the probe becomes the default scheme; the production schemes stay underneath.
                services.AddAuthentication(ProbeAuthentication.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, ProbeAuthenticationHandler>(
                        ProbeAuthentication.SchemeName,
                        _ => { });
            }

            // Last, so a suite can replace anything above.
            _configureServices?.Invoke(services);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        // After the host, so no connection is open when the database is dropped.
        await _database.DisposeAsync();
    }
}
