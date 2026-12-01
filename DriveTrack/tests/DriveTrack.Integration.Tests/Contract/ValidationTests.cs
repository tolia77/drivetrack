using DriveTrack.Application;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Integration.Tests.Support;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using ValidationException = DriveTrack.Application.Common.Errors.ValidationException;

namespace DriveTrack.Integration.Tests.Contract;

public class ValidationTests
{
    [Fact]
    public void The_seam_is_named_apart_from_FluentValidations_ValidateAndThrowAsync()
    {
        // FluentValidation's ValidateAndThrowAsync throws its own ValidationException with no ErrorCode, so
        // ours has a distinct name.
        var ours = typeof(ValidatorExtensions).GetMethod(nameof(ValidatorExtensions.EnsureValidAsync));

        Assert.NotNull(ours);
        Assert.Equal(typeof(Task), ours.ReturnType);
        Assert.Null(typeof(ValidatorExtensions).GetMethod("ValidateAndThrowAsync"));
    }

    [Fact]
    public async Task A_failing_command_throws_naming_every_offending_field()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var validator = new ProbeCommandValidator();

        var failure = await Assert.ThrowsAsync<ValidationException>(
            () => validator.EnsureValidAsync(
                new ProbeCommand(Title: null, Rating: 9),
                cancellationToken));

        Assert.Equal(ErrorCode.COMMON_VALIDATION_FAILED, failure.Code);

        Assert.Equal(
            ["Rating", "Title"],
            failure.FieldErrors.Select(field => field.Field).Order().ToArray());
    }

    [Fact]
    public async Task A_valid_command_returns_without_throwing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var validator = new ProbeCommandValidator();

        await validator.EnsureValidAsync(
            new ProbeCommand("Title", Rating: 3),
            cancellationToken);
    }

    [Fact]
    public async Task A_field_message_is_a_resource_key_the_catalogue_resolves()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var validator = new ProbeCommandValidator();

        var failure = await Assert.ThrowsAsync<ValidationException>(
            () => validator.EnsureValidAsync(
                new ProbeCommand("Title", Rating: 9),
                cancellationToken));

        var key = Assert.Single(failure.FieldErrors).MessageKey;

        Assert.Contains(key, Enum.GetNames<ErrorCode>(), StringComparer.Ordinal);
    }

    [Fact]
    public void Every_validator_in_the_application_assembly_resolves_from_AddApplication()
    {
        var services = new ServiceCollection();
        services.AddApplication();

        using var provider = services.BuildServiceProvider();

        var validatorInterfaces = ApplicationAssembly.Assembly
            .GetTypes()
            .Where(type => type is { IsAbstract: false, IsInterface: false })
            .SelectMany(type => type.GetInterfaces())
            .Where(candidate => candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() == typeof(IValidator<>))
            .Distinct()
            .ToArray();

        var unresolved = validatorInterfaces
            .Where(candidate => provider.GetService(candidate) is null)
            .Select(candidate => candidate.Name)
            .ToArray();

        Assert.Empty(unresolved);
    }

    [Fact]
    public void The_discovery_seam_finds_the_validators_it_is_pointed_at()
    {
        // Calls AddValidatorsFromAssembly directly, so it proves only discovery; the assembly AddApplication
        // points at is asserted above.
        var services = new ServiceCollection();
        services.AddValidatorsFromAssembly(typeof(ProbeCommandValidator).Assembly);

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetService<IValidator<ProbeCommand>>());
    }

    [Fact]
    public void No_file_under_the_web_project_names_FluentValidation()
    {
        var webDirectory = RepositoryLayout.ProjectDirectory("DriveTrack.Web");

        var offenders = Directory
            .EnumerateFiles(webDirectory, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                        || path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                        || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Where(path => !IsBuildOutput(path, webDirectory))
            .Where(path => File.ReadAllText(path).Contains("FluentValidation", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(webDirectory, path))
            .ToArray();

        Assert.Empty(offenders);
    }

    private static bool IsBuildOutput(string path, string root)
    {
        var segments = Path.GetRelativePath(root, path)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return segments.Any(segment =>
            segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            segment.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }
}
