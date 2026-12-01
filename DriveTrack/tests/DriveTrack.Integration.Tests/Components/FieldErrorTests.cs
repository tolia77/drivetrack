using System.Text.RegularExpressions;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Failures;
using DriveTrack.Web.Components.Shared.DesignSystem;

namespace DriveTrack.Integration.Tests.Components;

public class FieldErrorTests
{
    // A literal, or @Member resolved to the screen's own constant or property.
    private static readonly Regex InlineFieldsAttribute = new(
        @"InlineFields\s*=\s*""(?<value>[^""]*)""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // DtLocationPicker renders a DtFieldError too, so its field counts.
    private static readonly Regex FieldErrorField = new(
        @"<(?:DtFieldError|DtLocationPicker)\b[^>]*?\bField\s*=\s*""(?<value>[^""]*)""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex BannerTag = new(
        @"<DtFailureBanner\b(?<attributes>[^>]*)>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Razor comments are source, not markup, and must not satisfy a scan.
    private static readonly Regex RazorComment = new(
        @"@\*.*?\*@",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Singleline,
        TimeSpan.FromSeconds(5));

    private static readonly Regex StringLiteral = new(
        @"""(?<value>[^""]*)""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public async Task A_bounded_refusal_renders_under_the_input_it_is_about()
    {
        var html = await ComponentRenderer.RenderAsync<DtFieldError>(
            new Dictionary<string, object?>
            {
                ["Field"] = "PackageWeightKg",
                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure(
                        "PackageWeightKg",
                        nameof(ErrorCode.DELIVERY_PACKAGE_WEIGHT_TOO_LARGE)),
                ],
            });

        var text = SharedMarkup.TextOf(html);

        Assert.True(SharedMarkup.IsUkrainian(text), text);
        Assert.False(SharedMarkup.HasLatinWord(text), text);

        Assert.Contains("Вага вантажу завелика", text, StringComparison.Ordinal);
        Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);

        // No label: the input's own <label> is directly above.
        Assert.DoesNotContain("<strong>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_control_shows_nothing_for_a_field_that_is_not_its_own()
    {
        // The claim the subtraction rests on: each control renders only its own field.
        var html = await ComponentRenderer.RenderAsync<DtFieldError>(
            new Dictionary<string, object?>
            {
                ["Field"] = "DeliveryNotes",
                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure("PackageWeightKg", nameof(ErrorCode.COMMON_FIELD_REQUIRED)),
                    new ScreenFailure(null, nameof(ErrorCode.COMMON_CONFLICT)),
                ],
            });

        Assert.Equal(string.Empty, SharedMarkup.TextOf(html));
    }

    [Fact]
    public async Task A_nested_failure_is_claimed_by_the_input_the_form_actually_has()
    {
        // FailureKeys collapses Pickup.Latitude to Pickup once, so the banner and the control key alike.
        var failures = FailureKeys.For(new ValidationException(
            ErrorCode.COMMON_VALIDATION_FAILED,
            "refused",
            [new FieldError("Pickup.Latitude", nameof(ErrorCode.COMMON_COORDINATE_OUT_OF_RANGE))]));

        var html = await ComponentRenderer.RenderAsync<DtFieldError>(
            new Dictionary<string, object?>
            {
                ["Field"] = "Pickup",
                ["Failures"] = failures,
            });

        var text = SharedMarkup.TextOf(html);

        Assert.True(SharedMarkup.IsUkrainian(text), text);
        Assert.False(SharedMarkup.HasLatinWord(text), text);
    }

    [Fact]
    public async Task Two_fields_failing_at_once_each_render_under_their_own_input()
    {
        IReadOnlyList<ScreenFailure> failures =
        [
            new ScreenFailure("Model", nameof(ErrorCode.COMMON_FIELD_REQUIRED)),
            new ScreenFailure("CapacityKg", nameof(ErrorCode.FLEET_CAPACITY_NOT_POSITIVE)),
        ];

        var model = await ComponentRenderer.RenderAsync<DtFieldError>(
            new Dictionary<string, object?> { ["Field"] = "Model", ["Failures"] = failures });

        var capacity = await ComponentRenderer.RenderAsync<DtFieldError>(
            new Dictionary<string, object?> { ["Field"] = "CapacityKg", ["Failures"] = failures });

        Assert.Equal(1, SharedMarkup.Occurrences(model, "role=\"alert\""));
        Assert.Equal(1, SharedMarkup.Occurrences(capacity, "role=\"alert\""));

        Assert.NotEqual(SharedMarkup.TextOf(model), SharedMarkup.TextOf(capacity));
    }

    [Fact]
    public async Task A_failure_on_a_field_the_screen_does_not_render_still_reaches_the_banner()
    {
        var html = await ComponentRenderer.RenderAsync<DtFailureBanner>(
            new Dictionary<string, object?>
            {
                ["InlineFields"] = "RecipientName,Assets",
                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure("RecipientName", nameof(ErrorCode.COMMON_FIELD_REQUIRED)),
                    new ScreenFailure("CaptureLocation", nameof(ErrorCode.COMMON_FIELD_REQUIRED)),
                ],
            });

        Assert.Equal(1, SharedMarkup.Occurrences(html, "alert alert-danger"));

        var text = SharedMarkup.TextOf(html);

        Assert.Contains("Місце вручення", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Хто отримав", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failure_that_names_no_field_is_never_claimed()
    {
        // 403, 404 and 409 carry no field, so no claim list can subtract them.
        var html = await ComponentRenderer.RenderAsync<DtFailureBanner>(
            new Dictionary<string, object?>
            {
                ["InlineFields"] = "Model,LicensePlate,CapacityKg,Mileage",
                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure(null, nameof(ErrorCode.FLEET_VEHICLE_IN_USE)),
                ],
            });

        Assert.Equal(1, SharedMarkup.Occurrences(html, "alert alert-danger"));
        Assert.True(SharedMarkup.IsUkrainian(SharedMarkup.TextOf(html)));
    }

    [Fact]
    public async Task A_banner_given_no_list_still_shows_everything()
    {
        // An unset list claims nothing.
        var html = await ComponentRenderer.RenderAsync<DtFailureBanner>(
            new Dictionary<string, object?>
            {
                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure("Model", nameof(ErrorCode.COMMON_FIELD_REQUIRED)),
                    new ScreenFailure("CapacityKg", nameof(ErrorCode.FLEET_CAPACITY_NOT_POSITIVE)),
                ],
            });

        // One alert region, with both refusals listed inside it.
        Assert.Equal(1, SharedMarkup.Occurrences(html, "alert alert-danger"));
        Assert.Equal(2, SharedMarkup.Occurrences(html, "dt-banner__item"));
    }

    [Fact]
    public void Every_field_a_banner_claims_is_one_the_same_screen_renders_a_control_for()
    {
        // The one way a refusal goes missing is a claimed name with no DtFieldError under it.
        // Every branch of a computed list counts.
        var offenders = new List<string>();

        foreach (var (path, source) in Screens())
        {
            var rendered = Rendered(path, source);

            offenders.AddRange(Claimed(source)
                .Where(field => !rendered.Contains(field))
                .Select(field => $"{Path.GetFileName(path)}: {field}"));
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_screen_that_renders_a_field_control_also_tells_its_banner_about_it()
    {
        // The reverse: an unclaimed control shows its sentence twice.
        var offenders = new List<string>();

        foreach (var (path, source) in Screens())
        {
            var rendered = Rendered(path, source);

            if (rendered.Count == 0)
            {
                continue;
            }

            // The union across branches; the forward test holds each branch to what it claims.
            var claimed = Claimed(source);

            offenders.AddRange(rendered
                .Where(field => !claimed.Contains(field))
                .Select(field => $"{Path.GetFileName(path)}: {field}"));
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_banner_on_a_screen_with_field_controls_is_given_the_list()
    {
        // Every banner copy must carry the list. Matched on the parsed tag rather than a substring,
        // so spacing, attribute order or a comment cannot fool it.
        var offenders = new List<string>();

        foreach (var (path, source) in Screens())
        {
            if (!FieldErrorField.IsMatch(source))
            {
                continue;
            }

            foreach (Match banner in BannerTag.Matches(source))
            {
                var attributes = banner.Groups["attributes"].Value;

                // The delivery search boxes' own banners read a separate sink, so only banners on _failures must subtract.
                if (!attributes.Contains("Failures=\"_failures\"", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!attributes.Contains("InlineFields", StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(path)}: {banner.Value.Trim()}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_field_control_addresses_its_field_by_name_and_never_by_a_lambda()
    {
        // `For="@(() => ...)"` puts a `=>` inside an attribute, which breaks the localization scan; assert it absent.
        var source = SharedMarkup.ReadShared("DtFieldError.razor");

        Assert.Contains("public string? Field", source, StringComparison.Ordinal);
        Assert.DoesNotContain("=>", GetMarkup(source), StringComparison.Ordinal);

        var offenders = Directory
            .GetFiles(SharedMarkup.ComponentsDirectory, "*.razor", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path)
                .Contains("<ValidationMessage", StringComparison.Ordinal))
            .Select(path => Path.GetFileName(path))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(offenders);
    }

    private static IEnumerable<(string Path, string Source)> Screens() =>
        Directory
            .GetFiles(SharedMarkup.ComponentsDirectory, "*.razor", SearchOption.AllDirectories)
            .Select(path => (path, RazorComment.Replace(File.ReadAllText(path), " ")));

    private static HashSet<string> Rendered(string path, string source) =>
        FieldErrorField
            .Matches(source)
            .Select(match => match.Groups["value"].Value)
            .Where(field => !IsPassedThrough(path, source, field))
            .ToHashSet(StringComparer.Ordinal);

    // Only the exact `@Field` pass-through is exempt; any other expression is a screen naming a field.
    private static bool IsPassedThrough(string path, string source, string field) =>
        field == "@Field"
        && path.StartsWith(SharedMarkup.SharedDirectory, StringComparison.Ordinal)
        && source.Contains("public string? Field", StringComparison.Ordinal);

    // Every string literal in the member's declaration is taken as a branch, so no branch goes unchecked.
    private static HashSet<string> Claimed(string source) =>
        InlineFieldsAttribute
            .Matches(source)
            .Select(match => match.Groups["value"].Value)
            .SelectMany(value => value.StartsWith('@') ? Branches(source, value[1..]) : [value])
            .SelectMany(FailureKeys.Names)
            .ToHashSet(StringComparer.Ordinal);

    private static string[] Branches(string source, string member)
    {
        var declaration = new Regex(
            @"\bstring\s+" + Regex.Escape(member) + @"\s*(?:=>|=)(?<body>[^;]*);",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5))
            .Match(source);

        Assert.True(declaration.Success, $"No declaration of {member} to resolve InlineFields from.");

        var branches = StringLiteral
            .Matches(declaration.Groups["body"].Value)
            .Select(literal => literal.Groups["value"].Value)
            .ToArray();

        Assert.NotEmpty(branches);

        return branches;
    }

    // Comments are stripped: they may quote the construct this test forbids.
    private static string GetMarkup(string source)
    {
        var index = source.IndexOf("@code", StringComparison.Ordinal);
        var markup = index < 0 ? source : source[..index];

        return Regex.Replace(
            markup,
            @"@\*.*?\*@",
            " ",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));
    }
}
