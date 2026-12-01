using System.Globalization;
using System.Text.RegularExpressions;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Vehicles;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Vehicles;
using DriveTrack.Web.Components.Shared.DesignSystem;
using DriveTrack.Web.Components.Shared.Display;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

// Controls are found by their dt-* hook, never by variant: the variant is what gets asserted.
public class ComponentLibraryTests
{
    private static readonly Regex ContextualBadge = new(
        @"\btext-bg-[a-z]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    public static TheoryData<string, string, string> DualModeDialogs() => new()
    {
        { "Pages/Vehicles/VehiclesPage.razor", "dt-vehicle-save", "_form.Id is null" },
        { "Pages/Drivers/DriversPage.razor", "dt-driver-save", "_form.Id is null" },
        { "Pages/Deliveries/DeliveryFormDialog.razor", "dt-delivery-save", "_form.Id is null" },
        { "Pages/Shifts/ShiftsPage.razor", "dt-shift-save", "_form.Id is null" },
        { "Pages/Reviews/ReviewsPage.razor", "dt-review-save", "_editingId is null" },
    };

    public static TheoryData<DeliveryStatus, string> DeliveryFaces() => new()
    {
        { DeliveryStatus.Pending, "dt-status--pending" },
        { DeliveryStatus.InTransit, "dt-status--transit" },
        { DeliveryStatus.Delivered, "dt-status--delivered" },
        { DeliveryStatus.Failed, "dt-status--failed" },
    };

    // One filled star per whole point: 4.6 draws four, and only 5.0 earns a full row.
    public static TheoryData<double, RatingBand, int> RatedDrivers() => new()
    {
        { 5.0, RatingBand.Favourable, 5 },
        { 4.6, RatingBand.Favourable, 4 },
        { 4.0, RatingBand.Favourable, 4 },
        { 3.2, RatingBand.Neutral, 3 },
        { 2.1, RatingBand.Unfavourable, 2 },
    };

    [Fact]
    public void Every_piece_of_the_vocabulary_has_a_component_of_its_own()
    {
        foreach (var expected in new[]
                 {
                     "DtStatusLabel.razor", "DtRatingDisplay.razor", "DtBadge.razor",
                     "DtCard.razor", "DtSelect.razor", "DtTimelineEntry.razor",
                     "DtConnectionDock.razor",
                 })
        {
            Assert.True(
                File.Exists(Path.Combine(SharedMarkup.DesignSystemDirectory, expected)),
                $"Components/Shared/DesignSystem/{expected} is missing.");
        }
    }

    [Fact]
    public void No_component_renders_a_bootstrap_contextual_badge()
    {
        var offenders = Directory
            .GetFiles(SharedMarkup.ComponentsDirectory, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Where(path => ContextualBadge.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(SharedMarkup.ComponentsDirectory, path))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Theory]
    [MemberData(nameof(DeliveryFaces))]
    public async Task A_delivery_status_wears_the_status_class_its_face_declares(
        DeliveryStatus status,
        string modifier)
    {
        var html = await ComponentRenderer.RenderAsync<Web.Components.Shared.Display.DeliveryStatusLabel>(
            new Dictionary<string, object?> { ["Status"] = status });

        Assert.Contains($"dt-status {modifier}", html, StringComparison.Ordinal);

        Assert.True(
            SharedMarkup.IsUkrainian(SharedMarkup.TextOf(html)),
            $"The {status} label renders no word: it rendered '{SharedMarkup.TextOf(html)}'.");
    }

    [Theory]
    [InlineData(true, "dt-status--running")]
    [InlineData(false, "dt-status--finished")]
    public async Task A_shift_state_wears_the_status_shape_rather_than_a_badge(bool isOpen, string modifier)
    {
        var html = await ComponentRenderer.RenderAsync<Web.Components.Shared.Display.ShiftStateLabel>(
            new Dictionary<string, object?> { ["IsOpen"] = isOpen });

        Assert.Contains($"dt-status {modifier}", html, StringComparison.Ordinal);
        Assert.DoesNotContain("text-bg-", html, StringComparison.Ordinal);
        Assert.True(SharedMarkup.IsUkrainian(SharedMarkup.TextOf(html)));
    }

    [Fact]
    public async Task A_delivery_status_with_no_face_fails_loudly()
    {
        await Assert.ThrowsAnyAsync<ArgumentOutOfRangeException>(() =>
            ComponentRenderer.RenderAsync<Web.Components.Shared.Display.DeliveryStatusLabel>(
                new Dictionary<string, object?> { ["Status"] = (DeliveryStatus)99 }));
    }

    [Fact]
    public async Task A_status_face_with_no_class_fails_loudly()
    {
        await Assert.ThrowsAnyAsync<ArgumentOutOfRangeException>(() =>
            ComponentRenderer.RenderAsync<DtStatusLabel>(
                new Dictionary<string, object?> { ["Face"] = (DtStatusFace)99 }));
    }

    [Fact]
    public async Task An_unrated_driver_shows_words_and_neither_stars_nor_a_zero()
    {
        var html = await ComponentRenderer.RenderAsync<DtRatingDisplay>(
            new Dictionary<string, object?> { ["Rating"] = null });

        Assert.Contains("dt-rating--unrated", html, StringComparison.Ordinal);

        var text = SharedMarkup.TextOf(html);

        Assert.True(SharedMarkup.IsUkrainian(text), $"The unrated state reads '{text}'.");
        Assert.DoesNotContain('0', text);
        Assert.DoesNotContain('★', text);
        Assert.DoesNotContain('☆', text);

        foreach (var band in Enum.GetValues<RatingBand>())
        {
            Assert.DoesNotContain(
                ReviewViewsClass(band),
                html,
                StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(RatedDrivers))]
    public async Task A_rated_driver_shows_its_band_its_stars_and_its_number(
        double rating,
        RatingBand band,
        int filled)
    {
        var html = await ComponentRenderer.RenderAsync<DtRatingDisplay>(
            new Dictionary<string, object?> { ["Rating"] = rating });

        Assert.Contains(ReviewViewsClass(band), html, StringComparison.Ordinal);

        var text = SharedMarkup.TextOf(html);

        Assert.Equal(filled, text.Count(character => character == '★'));
        Assert.Equal(5 - filled, text.Count(character => character == '☆'));

        Assert.Contains(rating.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("uk-UA")), text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DtBadgeVariant.Neutral, "dt-badge")]
    [InlineData(DtBadgeVariant.Overdue, "dt-badge--overdue")]
    [InlineData(DtBadgeVariant.Role, "dt-badge--role")]
    public async Task A_badge_is_a_pill_that_never_looks_like_a_status_label(
        DtBadgeVariant variant,
        string expected)
    {
        var html = await ComponentRenderer.RenderAsync<DtBadge>(
            new Dictionary<string, object?> { ["Variant"] = variant });

        Assert.Contains(expected, html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-status", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_badge_variant_with_no_class_fails_loudly()
    {
        await Assert.ThrowsAnyAsync<ArgumentOutOfRangeException>(() =>
            ComponentRenderer.RenderAsync<DtBadge>(
                new Dictionary<string, object?> { ["Variant"] = (DtBadgeVariant)99 }));
    }

    [Fact]
    public void The_overdue_marker_is_the_badge_on_both_screens_that_draw_one()
    {
        foreach (var file in new[] { "Pages/Deliveries/DeliveriesPage.razor", "Pages/Deliveries/MyDeliveriesPage.razor" })
        {
            var markup = SharedMarkup.ReadComponent(file.Split('/'));

            Assert.Contains(
                "DtBadgeVariant.Overdue",
                markup,
                StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(DualModeDialogs))]
    public void The_save_action_follows_the_mode_its_dialog_is_in(string file, string hook, string creating)
    {
        // Read from source: a statically rendered screen holds an empty form, so the edit arm is
        // unreachable by rendering. The create arm is rendered in the next test.
        var markup = SharedMarkup.ReadComponent(file.Split('/'));

        Assert.Contains($@"class=""{hook} @SaveVariant""", markup, StringComparison.Ordinal);

        var variant = Regex.Match(
            markup,
            @"private string SaveVariant =>\s*(?<condition>[^\r\n]+)\s*\?\s*""(?<create>[^""]+)""\s*:\s*""(?<edit>[^""]+)"";",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(variant.Success, $"{file} does not resolve its save variant from the dialog's mode.");
        Assert.Equal(creating, variant.Groups["condition"].Value.Trim());
        Assert.Equal("btn btn-primary", variant.Groups["create"].Value);
        Assert.Equal("btn btn-secondary", variant.Groups["edit"].Value);
    }

    [Fact]
    public async Task A_freshly_opened_create_dialog_renders_the_create_action()
    {
        var html = await ComponentRenderer.RenderAsync<Web.Components.Pages.Vehicles.VehiclesPage>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubDispatcher());
                services.AddSingleton<IVehicleService>(new StubFleet());
            });

        var save = Regex.Match(
            html,
            @"<button[^>]*\bclass=""(?<classes>[^""]*\bdt-vehicle-save\b[^""]*)",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(
            save.Success,
            $"No save button carrying 'dt-vehicle-save' in:{Environment.NewLine}{html}");

        var classes = save.Groups["classes"].Value;

        Assert.Contains("btn-primary", classes, StringComparison.Ordinal);
        Assert.DoesNotContain("btn-secondary", classes, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Pages/Admin/ClientsPage.razor", "dt-client-save")]
    [InlineData("Pages/Shifts/MyShiftsPage.razor", "dt-shift-save")]
    public void An_edit_only_dialog_saves_with_the_edit_action_and_nothing_else(string file, string hook)
    {
        var markup = SharedMarkup.ReadComponent(file.Split('/'));

        Assert.Contains($@"btn btn-secondary {hook}", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveVariant", markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_paged_table_draws_the_pager_under_its_rows_and_an_empty_one_draws_none()
    {
        var paged = await RenderTableAsync(Page(offset: 0, count: 10, total: 86));
        var empty = await RenderTableAsync(new Paged<string>([], 0, 0, 10));

        Assert.Contains("dt-pager", paged, StringComparison.Ordinal);
        Assert.True(
            paged.IndexOf("dt-pager", StringComparison.Ordinal) > paged.IndexOf("</table>", StringComparison.Ordinal),
            "The pager must close the table's box, under the rows.");
        Assert.Contains("dt-table-scroll--paged", paged, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-pager", empty, StringComparison.Ordinal);
        Assert.Contains("dt-table-empty", empty, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-table-note", paged, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_range_names_the_rows_on_screen_and_the_total_they_were_cut_from()
    {
        var first = await RenderTableAsync(Page(offset: 0, count: 10, total: 86));

        Assert.Contains("1–10 з 86 доставок", first, StringComparison.Ordinal);

        // Ukrainian uses the singular for a count ending in one, except eleven.
        var single = await RenderTableAsync(Page(offset: 20, count: 1, total: 21));

        Assert.Contains("21–21 з 21 доставки", single, StringComparison.Ordinal);

        var eleven = await RenderTableAsync(Page(offset: 10, count: 1, total: 11));

        Assert.Contains("11–11 з 11 доставок", eleven, StringComparison.Ordinal);

        // English uses the singular after exactly one.
        var one = await RenderTableAsync(Page(offset: 0, count: 1, total: 1), CultureInfo.GetCultureInfo("en-US"));

        Assert.Contains("1–1 of 1 delivery", one, StringComparison.Ordinal);
        Assert.DoesNotContain("of 1 deliveries", one, StringComparison.Ordinal);

        var english = await RenderTableAsync(Page(offset: 40, count: 10, total: 86), CultureInfo.GetCultureInfo("en-US"));

        Assert.Contains("41–50 of 86 deliveries", english, StringComparison.Ordinal);
        Assert.Contains("Rows per page", english, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Pages of deliveries\"", english, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_first_page_draws_the_design_s_window_and_disables_previous_without_hiding_it()
    {
        var html = await RenderTableAsync(Page(offset: 0, count: 10, total: 86));

        Assert.Equal([1, 2, 3, 9], PageNumbers(html));
        Assert.Single(Regex.Matches(html, "dt-pager__gap", RegexOptions.None, TimeSpan.FromSeconds(5)));
        Assert.Matches(@"aria-current=""page""[^>]*aria-label=""Сторінка 1""|aria-label=""Сторінка 1""[^>]*aria-current=""page""", html);

        Assert.Matches(@"<button[^>]*dt-pager-previous[^>]*disabled", html);
        Assert.DoesNotMatch(@"<button[^>]*dt-pager-next[^>]*disabled", html);
    }

    [Fact]
    public async Task A_middle_page_shows_its_neighbours_and_both_ends_with_a_gap_on_each_side()
    {
        var html = await RenderTableAsync(Page(offset: 40, count: 10, total: 86));

        Assert.Equal([1, 4, 5, 6, 9], PageNumbers(html));
        Assert.Equal(2, Regex.Matches(html, "dt-pager__gap", RegexOptions.None, TimeSpan.FromSeconds(5)).Count);
        Assert.Contains("Сторінка 5 з 9", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_page_shows_the_range_and_the_size_and_no_page_buttons()
    {
        var html = await RenderTableAsync(Page(offset: 0, count: 5, total: 5));

        Assert.Contains("dt-pager__info", html, StringComparison.Ordinal);
        Assert.Contains("1–5 з 5 доставок", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-pager__pages", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-pager-next", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task While_a_page_loads_the_bar_keeps_its_numbers_and_disables_every_button()
    {
        var html = await RenderTableAsync(Page(offset: 40, count: 10, total: 86), isLoading: true);

        Assert.Contains("dt-table-skeleton", html, StringComparison.Ordinal);
        Assert.Contains("41–50 з 86 доставок", html, StringComparison.Ordinal);

        var buttons = Regex.Matches(
            html,
            @"<button[^>]*dt-pager[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.NotEmpty(buttons);
        Assert.All(buttons, button => Assert.Contains("disabled", button.Value, StringComparison.Ordinal));
        Assert.Matches(@"<select[^>]*dt-pager-size[^>]*disabled|<select[^>]*disabled[^>]*dt-pager-size", html);
    }

    [Fact]
    public async Task The_phone_bar_is_drawn_beside_the_desktop_one_with_its_own_status_line()
    {
        var html = await RenderTableAsync(Page(offset: 10, count: 10, total: 20));

        Assert.Contains("dt-pager--desktop", html, StringComparison.Ordinal);
        Assert.Contains("dt-pager--phone", html, StringComparison.Ordinal);
        Assert.Contains("Сторінка 2 з 2", html, StringComparison.Ordinal);
        Assert.Contains("Попередня", html, StringComparison.Ordinal);
        Assert.Contains("Наступна", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_table_in_the_tree_is_paged_and_none_admits_a_cut_off_page()
    {
        var tables = Directory
            .GetFiles(SharedMarkup.ComponentsDirectory, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.StartsWith(SharedMarkup.SharedDirectory, StringComparison.Ordinal))
            .SelectMany(path => Regex
                .Matches(
                    File.ReadAllText(path),
                    @"<DtDataTable\b(?<attributes>[^>]*)>",
                    RegexOptions.Singleline,
                    TimeSpan.FromSeconds(5))
                .Select(match => (
                    Screen: Path.GetRelativePath(SharedMarkup.ComponentsDirectory, path),
                    Attributes: match.Groups["attributes"].Value)))
            .ToArray();

        // Ten screens, eleven tables: the reviews screen draws one of two by role.
        Assert.Equal(11, tables.Length);

        var unpaged = tables
            .Where(table => !table.Attributes.Contains("Page=", StringComparison.Ordinal)
                || !table.Attributes.Contains("OnPage=", StringComparison.Ordinal)
                || !table.Attributes.Contains("CountOne=", StringComparison.Ordinal)
                || !table.Attributes.Contains("CountMany=", StringComparison.Ordinal)
                || table.Attributes.Contains("IsTruncated", StringComparison.Ordinal)
                || table.Attributes.Contains("Items=", StringComparison.Ordinal))
            .Select(table => table.Screen)
            .ToArray();

        Assert.Empty(unpaged);
    }

    [Fact]
    public void An_empty_option_clears_a_value_the_model_can_leave_unset()
    {
        // BindConverter refuses "" for an int?, which would stop filters being cleared and drivers unassigned.
        Assert.True(DtSelectBinding.TryRead<int?>(string.Empty, out var cleared));
        Assert.Null(cleared);

        Assert.True(DtSelectBinding.TryRead<DeliveryStatus?>(null, out var anyStatus));
        Assert.Null(anyStatus);
    }

    [Fact]
    public void An_empty_option_never_writes_a_zero_as_though_it_meant_absence()
    {
        // A non-nullable default (0, an enum's first member) is a real answer, so "" must not write one.
        Assert.False(DtSelectBinding.TryRead<int>(string.Empty, out _));
        Assert.False(DtSelectBinding.TryRead<DeliveryStatus>(string.Empty, out _));
    }

    [Fact]
    public void A_real_option_is_read_as_the_value_the_model_holds()
    {
        Assert.True(DtSelectBinding.TryRead<int?>("7", out var id));
        Assert.Equal(7, id);

        Assert.True(DtSelectBinding.TryRead<DeliveryStatus?>("Delivered", out var status));
        Assert.Equal(DeliveryStatus.Delivered, status);
    }

    [Fact]
    public void An_answer_this_type_cannot_hold_leaves_the_value_where_it_was()
    {
        Assert.False(DtSelectBinding.TryRead<int?>("сім", out _));
        Assert.False(DtSelectBinding.TryRead<DeliveryStatus?>("Отримано", out _));
    }

    [Fact]
    public async Task A_dialog_always_carries_a_close_in_its_head_whatever_actions_it_was_given()
    {
        // On a phone there is no backdrop or Escape key, so the head's Close is the one exit always on
        // screen; it has its own hook so the test can tell it from the foot's.
        var withActions = await ComponentRenderer.RenderAsync<DtDialog>(
            new Dictionary<string, object?>
            {
                ["Title"] = "Заголовок",
                ["Actions"] = (RenderFragment)(builder => builder.AddContent(0, "Дія")),
            });

        var plain = await ComponentRenderer.RenderAsync<DtDialog>(
            new Dictionary<string, object?> { ["Title"] = "Заголовок" });

        Assert.Contains("dt-dialog-dismiss", withActions, StringComparison.Ordinal);
        Assert.Contains("dt-dialog-dismiss", plain, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-dialog-close", withActions, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-dialog-close", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-dialog-actions", plain, StringComparison.Ordinal);
        Assert.Contains("dt-dialog-actions", withActions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_connection_dock_keeps_the_hook_the_framework_finds_it_by()
    {
        // blazor.web.js reveals this element by its id alone; renaming it silently loses the notice.
        var html = await ComponentRenderer.RenderAsync<DtConnectionDock>();

        Assert.Contains(@"id=""blazor-error-ui""", html, StringComparison.Ordinal);
        Assert.Contains("dt-dock", html, StringComparison.Ordinal);
        Assert.Contains(@"class=""reload", html, StringComparison.Ordinal);

        var text = SharedMarkup.TextOf(html);

        Assert.True(SharedMarkup.IsUkrainian(text), $"The dock reads '{text}'.");
        Assert.False(SharedMarkup.HasLatinWord(text), $"The dock reads '{text}'.");
    }

    private static string ReviewViewsClass(RatingBand band) => band switch
    {
        RatingBand.Favourable => "dt-rating--favourable",
        RatingBand.Neutral => "dt-rating--neutral",
        RatingBand.Unfavourable => "dt-rating--unfavourable",
        _ => throw new ArgumentOutOfRangeException(nameof(band), band, null),
    };

    private static Paged<string> Page(int offset, int count, int total) =>
        new([.. Enumerable.Range(offset + 1, count).Select(row => "рядок " + row)], total, offset, 10);

    private static int[] PageNumbers(string html)
    {
        var desktop = html[..html.IndexOf("dt-pager--phone", StringComparison.Ordinal)];

        return
        [
            .. Regex.Matches(
                    desktop,
                    @"dt-pager__page""[^>]*>\s*(?<number>\d+)\s*</button>",
                    RegexOptions.None,
                    TimeSpan.FromSeconds(5))
                .Select(match => int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture)),
        ];
    }

    private static Task<string> RenderTableAsync(
        Paged<string> page,
        CultureInfo? culture = null,
        bool isLoading = false) =>
        ComponentRenderer.RenderAsync<DtDataTable<string>>(
            new Dictionary<string, object?>
            {
                ["Page"] = page,
                ["IsLoading"] = isLoading,
                ["CountOne"] = culture is null ? "доставки" : "delivery",
                ["CountMany"] = culture is null ? "доставок" : "deliveries",
                ["HeaderTemplate"] = (RenderFragment)(builder =>
                {
                    builder.OpenElement(0, "th");
                    builder.AddContent(1, "Назва");
                    builder.CloseElement();
                }),
                ["RowTemplate"] = (RenderFragment<string>)(item => builder =>
                {
                    builder.OpenElement(0, "td");
                    builder.AddContent(1, item);
                    builder.CloseElement();
                }),
            },
            culture: culture);

    private sealed class StubDispatcher : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(1);

        public UserRole Role => UserRole.Dispatcher;

        public DriverId? DriverId => null;

        public ClientId? ClientId => null;
    }

    // Static rendering dispatches no events, so the writes are never exercised.
    private sealed class StubFleet : IVehicleService
    {
        private static readonly VehicleSummary One =
            new(5, "Рено Мастер", "АА1234ВВ", 1200m, 42_000, new DateOnly(2026, 12, 1));

        public Task<Paged<VehicleSummary>> ListAsync(
            ListVehiclesQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<VehicleSummary>([One], query.Offset, query.Limit));

        public Task<IReadOnlyList<VehicleSummary>> ListAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VehicleSummary>>([One]);

        public Task<IReadOnlyList<VehicleSummary>> ListUnassignedAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VehicleSummary>>([One]);

        public Task<VehicleSummary> GetAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult(One);

        public Task<VehicleSummary> CreateAsync(
            CreateVehicleCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(One);

        public Task<VehicleSummary> UpdateAsync(
            int id,
            UpdateVehicleCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(One);

        public Task DeleteAsync(int id, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
