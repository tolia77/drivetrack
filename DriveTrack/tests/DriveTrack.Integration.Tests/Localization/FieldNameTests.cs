using System.Xml.Linq;
using DriveTrack.Application;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Failures;
using FluentValidation;
using FluentValidation.Validators;
using Microsoft.Extensions.DependencyInjection;
using ValidationException = DriveTrack.Application.Common.Errors.ValidationException;

namespace DriveTrack.Integration.Tests.Localization;

public class FieldNameTests
{
    // Written as literals by EfUserAccountRepository, which reflection can't see. RequestBodyBindingFilter's
    // wire-spelled names are excluded on purpose: they never reach a banner.
    private static readonly string[] NamedOutsideAValidator = ["Email", "Password"];

    // Explicit pairs: UiText's Rating is the driver-score column, a different word from the review form's box.
    private static readonly Dictionary<string, string> SameWordingAs = new(StringComparer.Ordinal)
    {
        ["Assets"] = "ProofPhotos",
        ["CapacityKg"] = "CapacityKg",
        ["CaptureLocation"] = "ProofLocation",
        ["CurrentPassword"] = "CurrentPassword",
        ["DeliveryNotes"] = "DeliveryNotes",
        ["Dropoff"] = "Dropoff",
        ["Email"] = "Email",
        ["EndedAt"] = "ShiftEndedAt",
        ["FirstName"] = "FirstName",
        ["LastName"] = "LastName",
        ["LicenseNumber"] = "LicenseNumber",
        ["LicensePlate"] = "LicensePlate",
        ["Mileage"] = "Mileage",
        ["Model"] = "Model",
        ["NewPassword"] = "NewPassword",
        ["NewPasswordConfirmation"] = "NewPasswordConfirmation",
        ["Note"] = "TimelineNote",
        ["PackageDetails"] = "PackageDetails",
        ["PackageWeightKg"] = "PackageWeightKg",
        ["Password"] = "Password",
        ["PasswordConfirmation"] = "PasswordConfirmation",
        ["PhoneNumber"] = "PhoneNumber",
        ["Pickup"] = "Pickup",
        ["Query"] = "AddressSearch",
        ["Rating"] = "ReviewRating",
        ["RecipientName"] = "ProofRecipientName",
        ["Signature"] = "ProofSignature",
        ["StartedAt"] = "ShiftStartedAt",
        ["Status"] = "Status",
        ["Text"] = "ReviewText",
        ["WindowLatestAt"] = "WindowLatestAt",
    };

    private static readonly string[] NotShownOnAForm = ["Limit", "Offset", "Sort"];

    [Fact]
    public void Every_field_a_validator_can_name_has_a_label()
    {
        var named = FieldsValidatorsCanName();

        Assert.NotEmpty(named);

        var labelled = Labels().Keys;

        var missing = named
            .Where(field => !labelled.Contains(field))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public void Every_field_label_is_reachable_from_a_validator()
    {
        var named = FieldsValidatorsCanName();

        var unreachable = Labels()
            .Keys
            .Where(key => !named.Contains(key))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(unreachable);
    }

    [Fact]
    public void A_label_is_looked_up_by_the_root_of_the_path_the_validator_wrote()
    {
        // Nested paths (`Pickup.Latitude`, `Assets[0]`) are cut to their root, which is what the catalogue is keyed on.
        Assert.Equal("Pickup", Root("Pickup.Latitude"));
        Assert.Equal("Assets", Root("Assets[0]"));
        Assert.Equal("Email", Root("Email"));
    }

    [Fact]
    public void A_label_a_form_also_shows_is_worded_the_way_the_form_words_it()
    {
        var fields = Labels();
        var ui = UiTextValues();

        foreach (var (field, uiKey) in SameWordingAs)
        {
            Assert.True(fields.ContainsKey(field), $"FieldNames.resx has no entry for {field}.");
            Assert.True(ui.ContainsKey(uiKey), $"UiText.resx has no entry for {uiKey}.");
            Assert.Equal(ui[uiKey], fields[field]);
        }

        var unaccounted = fields.Keys
            .Where(key => !SameWordingAs.ContainsKey(key) && !NotShownOnAForm.Contains(key, StringComparer.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(unaccounted);
    }

    private static HashSet<string> FieldsValidatorsCanName()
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

        Assert.NotEmpty(validatorInterfaces);

        var validators = validatorInterfaces
            .Select(candidate => Assert.IsAssignableFrom<IValidator>(provider.GetService(candidate)))
            .ToArray();

        // SetValidator children never name a root: their rules arrive as e.g. `Pickup.Latitude`.
        var children = validators
            .SelectMany(validator => validator.CreateDescriptor().Rules)
            .SelectMany(rule => rule.Components)
            .Select(component => (component.Validator as IChildValidatorAdaptor)?.ValidatorType)
            .OfType<Type>()
            .ToHashSet();

        var named = new HashSet<string>(NamedOutsideAValidator, StringComparer.Ordinal);

        foreach (var validator in validators.Where(validator => !children.Contains(validator.GetType())))
        {
            // PropertyName is already OverridePropertyName-resolved, so this is the string the
            // rule would actually write into a FieldError.
            foreach (var rule in validator.CreateDescriptor().Rules)
            {
                if (Root(rule.PropertyName) is { } root)
                {
                    named.Add(root);
                }
            }
        }

        return named;
    }

    // Uses the production normalizer, not a copy.
    private static string? Root(string? propertyName) =>
        FailureKeys.For(
                new ValidationException(
                    ErrorCode.COMMON_VALIDATION_FAILED,
                    "field name probe",
                    [new FieldError(propertyName ?? string.Empty, nameof(ErrorCode.COMMON_VALIDATION_FAILED))]))
            [0]
            .Field;

    private static Dictionary<string, string> Labels() => ValuesOf("FieldNames.resx");

    private static Dictionary<string, string> UiTextValues() => ValuesOf("UiText.resx");

    private static Dictionary<string, string> ValuesOf(string fileName)
    {
        var path = Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
            "Resources",
            fileName);

        return XDocument.Load(path)
            .Root!
            .Elements("data")
            .ToDictionary(
                element => element.Attribute("name")?.Value ?? string.Empty,
                element => element.Element("value")?.Value ?? string.Empty,
                StringComparer.Ordinal);
    }
}
