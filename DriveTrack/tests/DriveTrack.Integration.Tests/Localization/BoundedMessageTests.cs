using System.Globalization;
using System.Xml.Linq;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Chat;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Application.Drivers;
using DriveTrack.Application.Notifications;
using DriveTrack.Application.Reviews;
using DriveTrack.Application.Shifts;
using DriveTrack.Application.Vehicles;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Reviews;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Localization;

// Messages can't interpolate, so the limit typed into each catalogue is checked against the validator's constant.
public class BoundedMessageTests
{
    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk-UA");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    // Written out: nothing links a resource string to a constant. Completeness is checked below.
    private static readonly (ErrorCode Code, decimal[] Limits)[] Bounds =
    [
        (ErrorCode.COMMON_PAGING_LIMIT_INVALID, [PageCeiling]),
        (ErrorCode.AUTH_FIRST_NAME_TOO_LONG, [RegisterClientCommandValidator.NameMaximumLength]),
        (ErrorCode.AUTH_LAST_NAME_TOO_LONG, [RegisterClientCommandValidator.NameMaximumLength]),
        (ErrorCode.AUTH_PASSWORD_TOO_LONG, [RegisterClientCommandValidator.PasswordMaximumLength]),
        (ErrorCode.FLEET_MODEL_TOO_LONG, [CreateVehicleCommandValidator.ModelMaximumLength]),
        (ErrorCode.FLEET_LICENSE_PLATE_TOO_LONG, [CreateVehicleCommandValidator.LicensePlateMaximumLength]),
        (ErrorCode.FLEET_LICENSE_NUMBER_TOO_LONG, [CreateDriverCommandValidator.LicenseNumberMaximumLength]),
        (ErrorCode.DELIVERY_PACKAGE_DETAILS_TOO_LONG, [CreateDeliveryCommandValidator.PackageDetailsMaximumLength]),
        (ErrorCode.DELIVERY_NOTES_TOO_LONG, [CreateDeliveryCommandValidator.DeliveryNotesMaximumLength]),
        (ErrorCode.DELIVERY_NOTE_TOO_LONG, [TimelineEntry.NoteMaximumLength]),
        (ErrorCode.DELIVERY_RECIPIENT_NAME_TOO_LONG, [CaptureProofCommandValidator.RecipientNameMaximumLength]),
        (ErrorCode.DELIVERY_PROOF_TOO_MANY_PHOTOS, [ProofAssetRules.MaximumPhotos]),
        (ErrorCode.DELIVERY_PROOF_ASSET_TOO_LARGE, [ProofAssetRules.MaximumAssetBytes / (1024 * 1024)]),
        (ErrorCode.DELIVERY_PLACE_QUERY_TOO_SHORT, [SearchPlacesQueryValidator.MinimumLength]),
        (ErrorCode.CHAT_MESSAGE_TEXT_TOO_LONG, [SendMessageCommandValidator.TextMaximumLength]),
        (ErrorCode.REVIEW_TEXT_TOO_LONG, [CreateReviewCommandValidator.TextMaximumLength]),
        (ErrorCode.REVIEW_RATING_OUT_OF_RANGE, [RatingScale.Minimum, RatingScale.Maximum]),

        // No figure on purpose: these state their bound in words.
        (ErrorCode.FLEET_CAPACITY_TOO_LARGE, []),
        (ErrorCode.DELIVERY_PACKAGE_WEIGHT_TOO_LARGE, []),
        (ErrorCode.FLEET_CAPACITY_NOT_POSITIVE, []),
        (ErrorCode.DELIVERY_PACKAGE_WEIGHT_NOT_POSITIVE, []),
        (ErrorCode.FLEET_MILEAGE_NEGATIVE, []),
        (ErrorCode.COMMON_COORDINATE_OUT_OF_RANGE, []),
    ];

    private const int PageCeiling = ListDeliveriesQueryValidator.MaximumLimit;

    private static readonly string[] BoundedSuffixes =
        ["_TOO_LONG", "_TOO_LARGE", "_TOO_SHORT", "_OUT_OF_RANGE", "_NOT_POSITIVE", "_NEGATIVE",
         "_PAGING_LIMIT_INVALID"];

    // An infix, so a future _TOO_MANY_ASSETS is caught too.
    private const string BoundedInfix = "_TOO_MANY_";

    public static TheoryData<ErrorCode, decimal> BoundedMessages()
    {
        var data = new TheoryData<ErrorCode, decimal>();

        foreach (var (code, limits) in Bounds)
        {
            foreach (var limit in limits)
            {
                data.Add(code, limit);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(BoundedMessages))]
    public void A_bounded_message_quotes_the_limit_its_rule_applies(ErrorCode code, decimal limit)
    {
        AssertQuotes(Value("ErrorMessages.resx", code), limit, Ukrainian, code);
        AssertQuotes(Value("ErrorMessages.en.resx", code), limit, English, code);
    }

    [Fact]
    public void The_list_validators_agree_on_one_page_ceiling()
    {
        // One paging sentence covers every list validator, so their ceilings must agree.
        int[] ceilings =
        [
            ListDeliveriesQueryValidator.MaximumLimit,
            ListVehiclesQueryValidator.MaximumLimit,
            ListShiftsQueryValidator.MaximumLimit,
            ListReviewsQueryValidator.MaximumLimit,
            ListNotificationAttemptsQueryValidator.MaximumLimit,
            ListDriversQueryValidator.MaximumLimit,
            ListClientsQueryValidator.MaximumLimit,
            ListDispatchersQueryValidator.MaximumLimit,
        ];

        Assert.All(ceilings, ceiling => Assert.Equal(PageCeiling, ceiling));
    }

    [Fact]
    public void Every_message_that_is_about_a_bound_is_paired_with_the_constant_behind_it()
    {
        var declared = Bounds.Select(bound => bound.Code).ToHashSet();

        var unpaired = Enum.GetValues<ErrorCode>()
            .Where(IsAboutABound)
            .Where(code => !declared.Contains(code))
            .Select(code => code.ToString())
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(unpaired);
    }

    private static bool IsAboutABound(ErrorCode code)
    {
        var name = code.ToString();

        return name.Contains(BoundedInfix, StringComparison.Ordinal)
            || BoundedSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal));
    }

    // Digit lookarounds: a plain Contains("100") would match "1000".
    private static void AssertQuotes(string sentence, decimal limit, CultureInfo culture, ErrorCode code)
    {
        var figure = limit.ToString(culture);

        var quoted = new System.Text.RegularExpressions.Regex(
            @"(?<![0-9])"
                + System.Text.RegularExpressions.Regex.Escape(figure)
                + @"(?![0-9])",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));

        Assert.True(
            quoted.IsMatch(sentence),
            $"{code} ({culture.Name}) does not quote {figure}: \"{sentence}\"");
    }

    private static string Value(string fileName, ErrorCode code)
    {
        var path = Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
            "Resources",
            fileName);

        var entry = XDocument.Load(path)
            .Root!
            .Elements("data")
            .SingleOrDefault(element => element.Attribute("name")?.Value == code.ToString());

        Assert.True(entry is not null, $"{fileName} has no entry for {code}.");

        return entry!.Element("value")?.Value ?? string.Empty;
    }
}
