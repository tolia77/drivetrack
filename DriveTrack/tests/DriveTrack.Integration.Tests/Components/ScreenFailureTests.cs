using System.Text.RegularExpressions;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Deliveries;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Failures;
using DriveTrack.Web.Components.Shared.DesignSystem;
using DriveTrack.Web.Components.Shared.Display;
using ValidationException = DriveTrack.Application.Common.Errors.ValidationException;

namespace DriveTrack.Integration.Tests.Components;

// The search-box half is asserted against PlaceSearch directly: ComponentRenderer renders statically
// and dispatches no events.
public class ScreenFailureTests
{
    // Both shapes are needed: [^;]* cannot cross a statement terminator, so the first misses
    // `await search.RunAsync(...); _failures = search.Failures;`.
    private static readonly Regex[] SearchWritingTheSubmitSink =
    [
        new(
            @"_failures\s*=[^;]*RunAsync",
            RegexOptions.Compiled | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5)),
        new(
            @"_failures\s*=[^;]*\.Failures",
            RegexOptions.Compiled | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5)),
    ];

    private static readonly PlaceMatch[] Matches =
    [
        new("Київ, вулиця Хрещатик, 1", new MapLocation(50.4472, 30.5222)),
    ];

    [Fact]
    public void Two_fields_keyed_alike_stay_two_failures()
    {
        // Most rules share COMMON_VALIDATION_FAILED, so de-duplicating on the key alone loses fields.
        var failures = FailureKeys.For(Refusal(
            ("PackageWeightKg", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
            ("DeliveryNotes", nameof(ErrorCode.COMMON_VALIDATION_FAILED))));

        Assert.Equal(
            [
                new ScreenFailure("PackageWeightKg", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
                new ScreenFailure("DeliveryNotes", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
            ],
            failures);
    }

    [Fact]
    public void One_field_refused_twice_is_still_one_sentence()
    {
        var failures = FailureKeys.For(Refusal(
            ("Assets[0]", nameof(ErrorCode.DELIVERY_PROOF_ASSET_TOO_LARGE)),
            ("Assets[1]", nameof(ErrorCode.DELIVERY_PROOF_ASSET_TOO_LARGE))));

        Assert.Equal(
            [new ScreenFailure("Assets", nameof(ErrorCode.DELIVERY_PROOF_ASSET_TOO_LARGE))],
            failures);
    }

    [Fact]
    public void A_nested_path_is_reported_against_the_input_the_form_has()
    {
        // The wire keeps `Pickup.Latitude`; a form has one box called Pickup.
        var failures = FailureKeys.For(Refusal(
            ("Pickup.Latitude", nameof(ErrorCode.COMMON_VALIDATION_FAILED))));

        Assert.Equal("Pickup", Assert.Single(failures).Field);
    }

    [Fact]
    public void A_failure_that_names_no_field_carries_the_code_and_no_field()
    {
        var conflict = FailureKeys.For(
            new ConflictException(ErrorCode.FLEET_VEHICLE_IN_USE, "vehicle in use"));

        Assert.Equal(
            [new ScreenFailure(null, nameof(ErrorCode.FLEET_VEHICLE_IN_USE))],
            conflict);

        var empty = FailureKeys.For(Refusal());

        Assert.Equal(
            [new ScreenFailure(null, nameof(ErrorCode.COMMON_VALIDATION_FAILED))],
            empty);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".Latitude")]
    [InlineData("[0]")]
    public void A_field_name_with_no_usable_root_is_reported_as_no_field(string field)
    {
        // An empty field key would otherwise resolve to itself and print a blank label.
        var failures = FailureKeys.For(Refusal((field, nameof(ErrorCode.COMMON_VALIDATION_FAILED))));

        Assert.Null(Assert.Single(failures).Field);
    }

    [Fact]
    public async Task A_banner_names_the_field_it_is_about_in_Ukrainian()
    {
        var html = await ComponentRenderer.RenderAsync<DtFailureBanner>(
            new Dictionary<string, object?>
            {
                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure("PackageWeightKg", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
                ],
            });

        var banner = SharedMarkup.ElementWithClass(html, "div", "alert-danger");
        var text = SharedMarkup.TextOf(banner);

        Assert.Contains("Вага вантажу, кг", text, StringComparison.Ordinal);
        Assert.True(SharedMarkup.IsUkrainian(text), text);

        // Asserted on what is left without the label, or deleting the message would stay green.
        var withoutLabel = text.Replace("Вага вантажу, кг", string.Empty, StringComparison.Ordinal);

        Assert.True(SharedMarkup.IsUkrainian(withoutLabel), text);

        Assert.False(SharedMarkup.HasLatinWord(text), text);
        Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Password", nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK))]
    [InlineData("PackageWeightKg", nameof(ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY))]
    public async Task A_message_that_already_names_its_field_is_not_labelled_twice(string field, string key)
    {
        // Sentences that already open with the field name get no label (no "Пароль: Пароль ...").
        // The second case carries a unit after a comma that the sentence does not repeat.
        var html = await ComponentRenderer.RenderAsync<DtFailureBanner>(
            new Dictionary<string, object?>
            {
                ["Failures"] = (IReadOnlyList<ScreenFailure>)[new ScreenFailure(field, key)],
            });

        Assert.DoesNotContain("<strong", html, StringComparison.Ordinal);

        var text = SharedMarkup.TextOf(SharedMarkup.ElementWithClass(html, "div", "alert-danger"));

        Assert.True(SharedMarkup.IsUkrainian(text), text);
        Assert.False(SharedMarkup.HasLatinWord(text), text);
    }

    [Fact]
    public async Task Two_fields_keyed_alike_render_as_two_labelled_banners()
    {
        var html = await ComponentRenderer.RenderAsync<DtFailureBanner>(
            new Dictionary<string, object?>
            {
                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure("PackageWeightKg", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
                    new ScreenFailure("DeliveryNotes", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
                ],
            });

        Assert.Equal(1, SharedMarkup.Occurrences(html, "alert alert-danger"));
        Assert.Equal(2, SharedMarkup.Occurrences(html, "dt-banner__item"));
        // `<strong` rather than `<strong>`: the scoped stylesheet adds an attribute.
        Assert.Equal(2, SharedMarkup.Occurrences(html, "<strong"));

        var text = SharedMarkup.TextOf(html);

        Assert.Contains("Вага вантажу, кг", text, StringComparison.Ordinal);
        Assert.Contains("Примітки", text, StringComparison.Ordinal);
        Assert.False(SharedMarkup.HasLatinWord(text), text);
    }

    [Fact]
    public async Task A_field_with_no_label_falls_back_to_the_message_alone()
    {
        var html = await ComponentRenderer.RenderAsync<DtFailureBanner>(
            new Dictionary<string, object?>
            {
                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure("Nonexistent", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
                ],
            });

        var text = SharedMarkup.TextOf(SharedMarkup.ElementWithClass(html, "div", "alert-danger"));

        Assert.False(SharedMarkup.HasLatinWord(text), text);
        Assert.True(SharedMarkup.IsUkrainian(text), text);
        Assert.DoesNotContain("<strong", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_box_that_searches_again_clears_only_its_own_refusal()
    {
        var pickup = new PlaceSearch(_ => { });
        var dropoff = new PlaceSearch(_ => { });

        await pickup.RunAsync(Refuses, TestContext.Current.CancellationToken);
        await dropoff.RunAsync(Refuses, TestContext.Current.CancellationToken);

        Assert.NotEmpty(pickup.Failures);
        Assert.NotEmpty(dropoff.Failures);

        await pickup.RunAsync(Finds, TestContext.Current.CancellationToken);

        Assert.Empty(pickup.Failures);
        Assert.Single(pickup.Matches);
        Assert.NotEmpty(dropoff.Failures);
    }

    [Fact]
    public async Task A_refused_search_reports_itself_and_leaves_the_other_box_alone()
    {
        var pickup = new PlaceSearch(_ => { });
        var dropoff = new PlaceSearch(_ => { });

        // Give the dropoff box something to lose first, or the assertion is about its initializer.
        await dropoff.RunAsync(Finds, TestContext.Current.CancellationToken);

        await pickup.RunAsync(Refuses, TestContext.Current.CancellationToken);

        Assert.Equal(
            [new ScreenFailure("Query", nameof(ErrorCode.COMMON_VALIDATION_FAILED))],
            pickup.Failures);

        Assert.Empty(pickup.Matches);

        Assert.Empty(dropoff.Failures);
        Assert.Single(dropoff.Matches);
    }

    [Fact]
    public void Neither_delivery_screen_lets_a_search_write_the_sink_the_submit_path_writes()
    {
        // Matched across the whole file, since a wrapped assignment spans lines. Files are discovered
        // across the whole component tree, because the search runs in DtLocationPicker under Shared/.
        var screens = Directory
            .GetFiles(SharedMarkup.ComponentsDirectory, "*.razor", SearchOption.AllDirectories)
            .Where(path => DrivesAPlaceSearch(File.ReadAllText(path)))
            .ToArray();

        // Not a count: a third screen adopting the box should widen this, not fail it.
        Assert.NotEmpty(screens);

        foreach (var screen in screens)
        {
            var source = File.ReadAllText(screen);

            Assert.All(
                SearchWritingTheSubmitSink,
                pattern => Assert.False(
                    pattern.IsMatch(source),
                    $"{Path.GetFileName(screen)} routes a box's search failure into the submit sink."));
        }
    }

    [Fact]
    public void Each_address_box_renders_its_own_failures_and_only_its_own()
    {
        var picker = SharedMarkup.ReadShared("DtLocationPicker.razor");

        Assert.Equal(1, SharedMarkup.Occurrences(picker, @"Failures=""Search.Failures"""));

        // The dispatcher's form is one component, hosted by the board (create) and the details page (edit).
        var board = SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveryFormDialog.razor");

        Assert.Equal(1, SharedMarkup.Occurrences(board, @"Search=""_form.PickupSearch"""));
        Assert.Equal(1, SharedMarkup.Occurrences(board, @"Search=""_form.DropoffSearch"""));

        var mine = SharedMarkup.ReadComponent("Pages", "Deliveries", "MyDeliveriesPage.razor");

        Assert.Equal(1, SharedMarkup.Occurrences(mine, @"Search=""_request.PickupSearch"""));
        Assert.Equal(1, SharedMarkup.Occurrences(mine, @"Search=""_request.DropoffSearch"""));

        // Counted on the parsed tag, outside Razor comments, rather than as a literal substring.
        Assert.Equal(1, BannersOver(board, "_failures"));
        Assert.Equal(1, BannersOver(mine, "_failures"));

        Assert.Equal(1 + FieldControls(board) + Pickers(board), Consumers(board, "_failures"));
        Assert.Equal(1 + FieldControls(mine) + Pickers(mine), Consumers(mine, "_failures"));
    }

    [Fact]
    public void One_file_under_Components_injects_the_error_catalogue_and_it_is_the_banner()
    {
        // .cs code-behind is swept too: an injected localizer in a partial would bypass a *.razor scan.
        var offenders = Directory
            .GetFiles(SharedMarkup.ComponentsDirectory, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Where(path => File.ReadAllText(path)
                .Contains("IStringLocalizer<ErrorMessages>", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(SharedMarkup.ComponentsDirectory, path))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                Path.Combine("Shared", "DesignSystem", "DtFailureBanner.razor"),
                Path.Combine("Shared", "DesignSystem", "DtFieldError.razor"),
            ],
            offenders);
    }

    private static bool DrivesAPlaceSearch(string source) =>
        source.Contains("PlaceSearch", StringComparison.Ordinal)
        || source.Contains("DtLocationPicker", StringComparison.Ordinal);

    private static string Markup(string source) =>
        Regex.Replace(source, @"@\*.*?\*@", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

    private static int BannersOver(string source, string sink) =>
        CountOf(source, @"<DtFailureBanner\b[^>]*\bFailures\s*=\s*""" + Regex.Escape(sink) + @"""");

    private static int FieldControls(string source) => CountOf(source, @"<DtFieldError\b[^>]*>");

    private static int Pickers(string source) => CountOf(source, @"<DtLocationPicker\b[^>]*>");

    private static int Consumers(string source, string sink) =>
        CountOf(source, @"Failures\s*=\s*""" + Regex.Escape(sink) + @"""");

    private static int CountOf(string source, string pattern) =>
        new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5))
            .Matches(Markup(source))
            .Count;

    private static ValidationException Refusal(params (string Field, string MessageKey)[] fields) =>
        new(
            ErrorCode.COMMON_VALIDATION_FAILED,
            "refused",
            fields.Select(field => new FieldError(field.Field, field.MessageKey)));

    private static Task<IReadOnlyList<PlaceMatch>> Finds(SearchPlacesQuery query, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<PlaceMatch>>(Matches);

    private static Task<IReadOnlyList<PlaceMatch>> Refuses(SearchPlacesQuery query, CancellationToken token) =>
        throw new ValidationException(
            ErrorCode.COMMON_VALIDATION_FAILED,
            "query too short",
            [new FieldError("Query", nameof(ErrorCode.COMMON_VALIDATION_FAILED))]);
}
