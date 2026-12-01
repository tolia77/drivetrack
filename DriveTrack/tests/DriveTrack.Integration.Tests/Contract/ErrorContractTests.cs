using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Xml.Linq;
using DriveTrack.Application;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Api.Envelope;

namespace DriveTrack.Integration.Tests.Contract;

public class ErrorContractTests
{
    private static readonly string ErrorMessagesResx = Path.Combine(
        RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
        "Resources",
        "ErrorMessages.resx");

    private static readonly ErrorCode[] Codes = Enum.GetValues<ErrorCode>();

    private static readonly string[] KnownPrefixes =
        ["COMMON_", "AUTH_", "FLEET_", "PERSISTENCE_", "DELIVERY_", "CHAT_", "REVIEW_", "SHIFT_"];

    private static readonly string[] ExpectedExceptionTypes =
    [
        nameof(ConflictException),
        nameof(DomainRuleException),
        nameof(ForbiddenException),
        nameof(NotFoundException),
        nameof(ValidationException),
    ];

    [Fact]
    public void Every_error_code_has_a_resource_key()
    {
        // Without this a new code reaches a user as its own member name.
        var keys = ResourceKeys();

        var missing = Codes
            .Select(code => code.ToString())
            .Where(name => !keys.Contains(name))
            .ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public void Every_resource_key_is_an_error_code()
    {
        // The reverse direction: UI strings belong in UiText.resx, not in the error catalogue.
        var names = Codes.Select(code => code.ToString()).ToHashSet(StringComparer.Ordinal);

        var strays = ResourceKeys().Where(key => !names.Contains(key)).Order().ToArray();

        Assert.Empty(strays);
    }

    [Fact]
    public void Every_error_code_is_screaming_snake_under_a_known_capability_prefix()
    {
        var offenders = Codes
            .Select(code => code.ToString())
            .Where(name => !IsScreamingSnake(name)
                || !KnownPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_failure_set_is_exactly_the_five_AD8_types()
    {
        var found = ApplicationAssembly.Assembly
            .GetTypes()
            .Where(type => typeof(DriveTrackException).IsAssignableFrom(type))
            .Where(type => !type.IsAbstract)
            .Select(type => type.Name)
            .Order()
            .ToArray();

        Assert.Equal(ExpectedExceptionTypes.Order().ToArray(), found);
    }

    [Fact]
    public void The_failure_set_shares_one_base_that_carries_a_code()
    {
        Assert.True(typeof(DriveTrackException).IsAbstract);

        var code = typeof(DriveTrackException).GetProperty(
            nameof(DriveTrackException.Code),
            BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(code);
        Assert.Equal(typeof(ErrorCode), code.PropertyType);
    }

    [Fact]
    public void Every_error_code_has_a_status()
    {
        // A member with no arm throws rather than returning a plausible 500.
        var offenders = new List<string>();

        foreach (var code in Codes)
        {
            try
            {
                var status = ErrorContract.StatusFor(code);

                if (status is < 400 or > 599)
                {
                    offenders.Add($"{code} -> {status}");
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                offenders.Add($"{code} -> unmapped");
            }
        }

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData(ErrorCode.COMMON_UNEXPECTED_ERROR, 500)]
    [InlineData(ErrorCode.COMMON_NOT_FOUND, 404)]
    [InlineData(ErrorCode.COMMON_VALIDATION_FAILED, 422)]
    [InlineData(ErrorCode.COMMON_CONFLICT, 409)]
    [InlineData(ErrorCode.AUTH_UNAUTHENTICATED, 401)]
    [InlineData(ErrorCode.AUTH_FORBIDDEN, 403)]
    [InlineData(ErrorCode.PERSISTENCE_UNIQUE_VIOLATION, 409)]
    [InlineData(ErrorCode.PERSISTENCE_CHECK_VIOLATION, 422)]
    public void The_status_map_splits_unique_from_check_violations(ErrorCode code, int expected)
    {
        // Unique is 409 and check is 422, so a rating of 6 is 422 whether the validator or the database
        // catches it.
        Assert.Equal(expected, ErrorContract.StatusFor(code));
    }

    [Theory]
    [InlineData(401, ErrorCode.AUTH_UNAUTHENTICATED)]
    [InlineData(403, ErrorCode.AUTH_FORBIDDEN)]
    [InlineData(404, ErrorCode.COMMON_NOT_FOUND)]
    [InlineData(409, ErrorCode.COMMON_CONFLICT)]
    [InlineData(400, ErrorCode.COMMON_VALIDATION_FAILED)]
    [InlineData(422, ErrorCode.COMMON_VALIDATION_FAILED)]
    [InlineData(415, ErrorCode.COMMON_UNEXPECTED_ERROR)]
    [InlineData(503, ErrorCode.COMMON_UNEXPECTED_ERROR)]
    public void The_default_code_map_names_the_failure_a_framework_status_stands_for(
        int statusCode,
        ErrorCode expected)
    {
        // The HTTP suite doesn't reach every arm; swapping 401 and 403 would otherwise go unnoticed.
        Assert.Equal(expected, ErrorContract.DefaultCodeFor(statusCode));
    }

    [Fact]
    public void The_resource_catalogue_is_reachable_through_the_resource_manager()
    {
        // Proves the .resx is embedded under the name IStringLocalizer<ErrorMessages> expects; a wrong name
        // fails nothing at build time and returns the key at run time.
        var manager = new ResourceManager(
            "DriveTrack.Web.Resources.ErrorMessages",
            typeof(Web.Resources.ErrorMessages).Assembly);

        var missing = Codes
            .Where(code => manager.GetString(code.ToString(), CultureInfo.GetCultureInfo("uk-UA")) is null)
            .Select(code => code.ToString())
            .ToArray();

        Assert.Empty(missing);
    }

    private static HashSet<string> ResourceKeys() =>
        XDocument.Load(ErrorMessagesResx)
            .Root!
            .Elements("data")
            .Select(element => element.Attribute("name")?.Value ?? string.Empty)
            .Where(name => !string.IsNullOrEmpty(name))
            .ToHashSet(StringComparer.Ordinal);

    private static bool IsScreamingSnake(string name) =>
        name.Length > 0
        && name.All(character => (character >= 'A' && character <= 'Z') || character == '_')
        && !name.StartsWith('_')
        && !name.EndsWith('_');
}
