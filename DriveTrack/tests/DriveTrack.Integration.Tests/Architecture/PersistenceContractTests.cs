using System.Reflection;
using DriveTrack.Application;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Architecture;

public class PersistenceContractTests
{
    private const string ValidConnectionString =
        "Host=localhost;Port=5432;Database=drivetrack;Username=drivetrack;Password=irrelevant";

    // Matched on the full path, so a same-named file in another project is still caught.
    private const string CompositionSurface = "DriveTrack.Infrastructure/DependencyInjection.cs";

    private const string PersistenceFolder = "DriveTrack.Infrastructure/Persistence/";

    private const string PersistenceNamespace = "DriveTrack.Application.Abstractions.Persistence";

    private static readonly Type[] Abstractions =
        typeof(ApplicationAssembly).Assembly
            .GetTypes()
            .Where(type => type.IsInterface
                && type.Namespace?.StartsWith("DriveTrack.Application.Abstractions", StringComparison.Ordinal) == true)
            .OrderBy(type => type.Name)
            .ToArray();

    [Fact]
    public void There_is_an_abstraction_surface_to_assert_against()
    {
        // An empty set would make every other test here vacuously true.
        Assert.NotEmpty(Abstractions);
    }

    [Fact]
    public void No_abstraction_returns_an_IQueryable()
    {
        var offenders = Abstractions
            .SelectMany(type => type.GetMethods())
            .Where(method => IsQueryable(method.ReturnType))
            .Select(method => $"{method.DeclaringType?.Name}.{method.Name}")
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_persistence_abstraction_returns_a_lazy_sequence()
    {
        // Persistence only (AD-6): a lazy query would hold its unit of work open while the caller iterates.
        // An outbound port may page lazily, as the asset store's listing does, since it holds no scope.
        var persistence = Abstractions
            .Where(type => type.Namespace is { } name
                && (name == PersistenceNamespace
                    || name.StartsWith(PersistenceNamespace + ".", StringComparison.Ordinal)))
            .ToArray();

        Assert.NotEmpty(persistence);

        var offenders = persistence
            .SelectMany(type => type.GetMethods())
            .Where(method => IsAsyncEnumerable(method.ReturnType))
            .Select(method => $"{method.DeclaringType?.Name}.{method.Name}")
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_asynchronous_abstraction_method_takes_a_cancellation_token()
    {
        var offenders = Abstractions
            .SelectMany(type => type.GetMethods())
            .Where(method => IsAsynchronous(method.ReturnType))
            .Where(method => !method.GetParameters()
                .Any(parameter => parameter.ParameterType == typeof(CancellationToken)))
            .Select(method => $"{method.DeclaringType?.Name}.{method.Name}")
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Timeline_repository_exposes_no_way_to_change_an_entry()
    {
        var offenders = typeof(ITimelineEntryRepository)
            .GetMembers()
            .Where(member => member.Name.Contains("Update", StringComparison.OrdinalIgnoreCase)
                || member.Name.Contains("Remove", StringComparison.OrdinalIgnoreCase)
                || member.Name.Contains("Delete", StringComparison.OrdinalIgnoreCase))
            // ListForDeliveryAsync names a delivery, not a deletion.
            .Where(member => !member.Name.StartsWith("ListForDelivery", StringComparison.Ordinal))
            .Select(member => member.Name)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_container_offers_the_context_only_through_its_factory()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(BuildConfiguration(), new TestHostEnvironment());

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(AppDbContext));
        Assert.Contains(
            services,
            descriptor => descriptor.ServiceType == typeof(IDbContextFactory<AppDbContext>));

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IUnitOfWorkFactory));
    }

    [Fact]
    public void The_container_registers_the_clock()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(BuildConfiguration(), new TestHostEnvironment());

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(TimeProvider));
    }

    [Fact]
    public void No_source_file_outside_persistence_names_the_context()
    {
        var root = RepositoryLayout.Source.FullName;

        var offenders = Directory
            .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path, root))
            .Select(path => RelativePath(path, root))
            .Where(relative => !relative.StartsWith(PersistenceFolder, StringComparison.Ordinal))
            .Where(relative => !relative.Equals(CompositionSurface, StringComparison.Ordinal))
            .Where(relative => File.ReadAllText(Path.Combine(root, relative))
                .Contains("AppDbContext", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_source_file_reads_the_ambient_clock()
    {
        // Comment lines are skipped so prose explaining the rule is not flagged.
        var root = RepositoryLayout.Source.FullName;

        var offenders = Directory
            .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path, root))
            .Where(path => File.ReadLines(path).Any(ReadsTheAmbientClock))
            .Select(path => RelativePath(path, root))
            .ToArray();

        Assert.Empty(offenders);
    }

    private static bool IsQueryable(Type type) =>
        type == typeof(IQueryable)
        || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IQueryable<>))
        || (type.IsGenericType
            && type.GetGenericArguments().Any(IsQueryable));

    private static bool IsAsyncEnumerable(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>);

    private static bool IsAsynchronous(Type type) =>
        type == typeof(Task)
        || type == typeof(ValueTask)
        || (type.IsGenericType
            && (type.GetGenericTypeDefinition() == typeof(Task<>)
                || type.GetGenericTypeDefinition() == typeof(ValueTask<>)));

    // DateTimeOffset is checked too, since every stored timestamp is one.
    private static bool ReadsTheAmbientClock(string line)
    {
        var code = line.TrimStart();
        if (code.StartsWith("//", StringComparison.Ordinal)
            || code.StartsWith("*", StringComparison.Ordinal))
        {
            return false;
        }

        return code.Contains("DateTime.UtcNow", StringComparison.Ordinal)
            || code.Contains("DateTime.Now", StringComparison.Ordinal)
            || code.Contains("DateTimeOffset.UtcNow", StringComparison.Ordinal)
            || code.Contains("DateTimeOffset.Now", StringComparison.Ordinal);
    }

    private static string RelativePath(string path, string root) =>
        Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');

    private static bool IsBuildOutput(string path, string root)
    {
        var segments = Path.GetRelativePath(root, path)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return segments.Any(segment =>
            segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            segment.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }

    private static IConfiguration BuildConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(WithConnectionString(ValidConnectionString))
            .Build();

    // AddInfrastructure also aborts startup without a JWT signing key.
    private static Dictionary<string, string?> WithConnectionString(string connectionString)
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = connectionString;

        return values;
    }
}
