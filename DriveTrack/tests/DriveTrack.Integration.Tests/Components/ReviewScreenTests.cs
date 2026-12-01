using System.Text.RegularExpressions;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Reviews;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages;
using DriveTrack.Web.Components.Pages.Reviews;
using DriveTrack.Web.Components.Shared.Display;
using Microsoft.Extensions.DependencyInjection;
using ReviewsScreen = DriveTrack.Web.Components.Pages.Reviews.ReviewsPage;

namespace DriveTrack.Integration.Tests.Components;

public class ReviewScreenTests
{
    private static readonly DateTimeOffset Noon = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    private static readonly AuthoredReviewSummary[] Mine =
    [
        new(1, 7, 5, RatingBand.Favourable, "усе було чудово", Noon),
        new(2, 8, 2, RatingBand.Unfavourable, "запізнилися на дві години", Noon),
    ];

    private static readonly ReviewSummary[] All =
    [
        new(
            1,
            7,
            5,
            RatingBand.Favourable,
            "усе було чудово",
            Noon,
            new DeliveryParty(3, "Олена Петренко"),
            new DeliveryParty(4, "Тарас Шевченко")),
        new(
            2,
            8,
            3,
            RatingBand.Neutral,
            "нічого особливого",
            Noon,
            new DeliveryParty(5, "Марія Коваль"),
            null),
    ];

    // Only delivery 9 is reviewable: 8 already has a review and 10 is still in transit.
    private static readonly AssignedDeliverySummary[] Own =
    [
        Delivery(8, DeliveryStatus.Delivered),
        Delivery(9, DeliveryStatus.Delivered),
        Delivery(10, DeliveryStatus.InTransit),
    ];

    private const int ReviewableDeliveryId = 9;

    private static readonly Regex PageHead = new(
        @"<div\b[^>]*class=""[^""]*\bdt-page-head\b[^""]*""[^>]*>(?<body>.*?)</div>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex HeaderCell = new(
        @"<th\b[^>]*>(?<body>.*?)</th>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex ActionsHeader = new(
        @"<th\b[^>]*class=""[^""]*\bdt-table-actions\b[^""]*""[^>]*>(?<body>.*?)</th>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex BodyRow = new(
        @"<tr\b[^>]*class=""[^""]*\bdt-table-row\b[^""]*""[^>]*>(?<body>.*?)</tr>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Cell = new(
        @"<td\b[^>]*>(?<body>.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex ActionsCell = new(
        @"<td\b[^>]*class=""[^""]*\bdt-table-actions\b[^""]*""[^>]*>(?<body>.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex LabelSpan = new(
        @"<span\b[^>]*class=""[^""]*\bdt-review-label\b[^""]*""[^>]*>(?<body>.*?)</span>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public async Task A_client_is_shown_what_they_wrote_and_a_way_to_write_another()
    {
        var html = await RenderAsync(UserRole.Client);

        Assert.Contains("dt-table-scroll", html, StringComparison.Ordinal);
        Assert.Equal(Mine.Length, SharedMarkup.Occurrences(html, "dt-table-row"));

        Assert.Contains("dt-review-create", html, StringComparison.Ordinal);
        Assert.Contains("Написати відгук", html, StringComparison.Ordinal);

        Assert.Contains("усе було чудово", html, StringComparison.Ordinal);
        Assert.Contains("запізнилися на дві години", html, StringComparison.Ordinal);

        Assert.DoesNotContain("Тарас Шевченко", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Марія Коваль", html, StringComparison.Ordinal);

        Assert.Contains("dt-review-delete", html, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-accept", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dispatcher_is_shown_every_review_and_offered_no_way_to_touch_one()
    {
        var html = await RenderAsync(UserRole.Dispatcher);

        Assert.Equal(All.Length, SharedMarkup.Occurrences(html, "dt-table-row"));

        Assert.Contains("Олена Петренко", html, StringComparison.Ordinal);
        Assert.Contains("Тарас Шевченко", html, StringComparison.Ordinal);

        Assert.Contains("Без водія", html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-review-create", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-review-edit", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-review-delete", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_administrator_moderates_and_is_offered_no_way_to_author()
    {
        var html = await RenderAsync(UserRole.Admin);

        Assert.Equal(All.Length, SharedMarkup.Occurrences(html, "dt-table-row"));

        Assert.Contains("dt-review-edit", html, StringComparison.Ordinal);
        Assert.Contains("dt-review-delete", html, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-accept", html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-review-create", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Написати відгук", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_driver_is_told_whose_screen_this_is_rather_than_shown_an_empty_table()
    {
        var html = await RenderAsync(UserRole.Driver);

        Assert.Contains("dt-review-refused", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-table-scroll", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-review-create", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-review-edit", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_rating_wears_the_class_its_band_earned_and_never_a_colour()
    {
        var client = await RenderAsync(UserRole.Client);
        var admin = await RenderAsync(UserRole.Admin);

        Assert.Contains(ReviewViews.ClassFor(RatingBand.Favourable), client, StringComparison.Ordinal);
        Assert.Contains(ReviewViews.ClassFor(RatingBand.Unfavourable), client, StringComparison.Ordinal);
        Assert.Contains(ReviewViews.ClassFor(RatingBand.Neutral), admin, StringComparison.Ordinal);

        Assert.DoesNotContain("#", ColourCandidates(client));
        Assert.DoesNotContain("#", ColourCandidates(admin));
    }

    [Fact]
    public void Each_band_resolves_to_the_token_the_palette_already_declared()
    {
        var theme = File.ReadAllText(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Styles", "_theme.scss"));

        foreach (var (band, token) in new[]
                 {
                     (RatingBand.Favourable, "--dt-rating-favourable"),
                     (RatingBand.Neutral, "--dt-rating-neutral"),
                     (RatingBand.Unfavourable, "--dt-rating-unfavourable"),
                 })
        {
            var selector = "." + ReviewViews.ClassFor(band).Split(' ')[1];
            var rule = Rule(theme, selector);

            Assert.Contains("var(" + token + ")", rule, StringComparison.Ordinal);
        }

        var none = Rule(theme, "." + ReviewViews.NoRatingClass.Split(' ')[1]);

        Assert.Contains("var(--dt-rating-unrated)", none, StringComparison.Ordinal);

        foreach (var verdict in new[]
                 {
                     "--dt-rating-favourable",
                     "--dt-rating-neutral",
                     "--dt-rating-unfavourable",
                 })
        {
            Assert.DoesNotContain(verdict, none, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Every_action_on_the_screen_carries_an_icon_beside_its_text()
    {
        var html = await RenderAsync(UserRole.Admin);

        var buttons = Regex.Matches(
                html,
                @"<button\b[^>]*>(?<body>.*?)</button>",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        Assert.NotEmpty(buttons);

        var bare = buttons
            .Where(body => !body.Contains("<svg", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(bare);
    }

    [Fact]
    public async Task Nothing_on_the_screen_is_written_in_English()
    {
        foreach (var role in new[] { UserRole.Client, UserRole.Dispatcher, UserRole.Admin, UserRole.Driver })
        {
            var text = Regex.Replace(
                await RenderAsync(role),
                @"<[^>]*>",
                " ",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5));

            var offenders = Regex.Matches(text, @"[A-Za-z]{3,}", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Select(match => match.Value)
                .Where(word => !string.Equals(word, "DriveTrack", StringComparison.Ordinal))
                .ToArray();

            Assert.Empty(offenders);
        }
    }

    [Fact]
    public async Task The_write_dialog_offers_the_scale_and_opens_on_its_default()
    {
        var html = await RenderAsync(UserRole.Client);

        var options = OptionValues(html, "review-rating");

        // Range takes a count, not an end.
        var expected = Enumerable
            .Range(RatingScale.Minimum, RatingScale.Maximum - RatingScale.Minimum + 1)
            .Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();

        Assert.Equal(expected, options);

        Assert.Equal(
            RatingScale.Default.ToString(System.Globalization.CultureInfo.InvariantCulture),
            SelectedOption(html, "review-rating"));

        Assert.Contains("review-delivery", html, StringComparison.Ordinal);
        Assert.Contains("review-text", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3.96)]
    [InlineData(3.94)]
    [InlineData(2.96)]
    [InlineData(2.9)]
    [InlineData(4d)]
    [InlineData(1d)]
    [InlineData(4.999)]
    public void The_number_a_reader_sees_and_the_band_it_wears_are_read_off_one_value(double average)
    {
        // Rounded once so the shown figure and its band agree: raw 3.96 formats as "4" but bands as neutral.
        var shown = double.Parse(
            ReviewViews.Format(average),
            System.Globalization.CultureInfo.CurrentCulture);

        Assert.Equal(ReviewViews.ClassFor(RatingScale.Band(shown)), ReviewViews.ClassFor(average));
    }

    [Fact]
    public async Task The_delivery_picker_offers_only_what_may_still_be_reviewed()
    {
        var html = await RenderAsync(UserRole.Client);

        Assert.Equal(
            [ReviewableDeliveryId.ToString(System.Globalization.CultureInfo.InvariantCulture)],
            OptionValues(html, "review-delivery"));
    }

    [Fact]
    public async Task The_picker_reads_every_review_and_every_delivery_rather_than_a_page_of_either()
    {
        // The review of delivery 8 is not on the table's page; the picker must still exclude it via its unpaged reads.
        var html = await RenderAsync(
            UserRole.Client,
            reviews: new StubReviews(paged: [Mine[0]]),
            pagedDeliveries: []);

        Assert.Equal(
            [ReviewableDeliveryId.ToString(System.Globalization.CultureInfo.InvariantCulture)],
            OptionValues(html, "review-delivery"));
    }

    [Fact]
    public async Task A_client_with_nothing_left_to_review_is_told_so_instead_of_being_offered_the_action()
    {
        var html = await RenderAsync(UserRole.Client, deliveries: [Delivery(10, DeliveryStatus.InTransit)]);

        Assert.DoesNotContain("dt-review-create", html, StringComparison.Ordinal);
        Assert.Contains("dt-review-nothing-to-review", html, StringComparison.Ordinal);

        Assert.Equal(Mine.Length, SharedMarkup.Occurrences(html, "dt-table-row"));
    }

    [Fact]
    public async Task The_screen_carries_its_heading_and_a_client_s_one_action_in_the_shared_page_head()
    {
        // <h1>: FocusOnNavigate Selector="h1" in Routes.razor looks for one.
        var html = await RenderAsync(UserRole.Client);

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");

        var body = head.Groups["body"].Value;

        Assert.Contains("<h1", body, StringComparison.Ordinal);

        Assert.Contains("<svg", body, StringComparison.Ordinal);

        Assert.Contains("dt-review-create", body, StringComparison.Ordinal);
        Assert.Contains("btn-primary", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Driver)]
    public async Task A_role_with_nothing_to_write_gets_the_same_heading_row_holding_only_the_title(
        UserRole role)
    {
        var html = await RenderAsync(role);

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");

        var body = head.Groups["body"].Value;

        Assert.Contains("<h1", body, StringComparison.Ordinal);
        Assert.Contains("<svg", body, StringComparison.Ordinal);
        Assert.DoesNotContain("<button", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Client)]
    [InlineData(UserRole.Admin)]
    public async Task Every_row_action_sits_in_the_shared_actions_cell(UserRole role)
    {
        // DtDataTable right-aligns the trailing cell via `td.dt-table-actions`, so the cell must wear that class.
        var html = await RenderAsync(role);

        var cells = ActionsCell.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        // Before the count: 0 == 0 would pass with no rows rendered.
        Assert.NotEmpty(cells);

        Assert.Equal(SharedMarkup.Occurrences(html, "dt-table-row"), cells.Length);

        foreach (var cell in cells)
        {
            Assert.Contains("dt-review-edit", cell, StringComparison.Ordinal);
            Assert.Contains("dt-review-delete", cell, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("dt-row-actions", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dispatcher_gets_a_head_and_rows_of_the_same_width_and_no_actions_column()
    {
        var html = await RenderAsync(UserRole.Dispatcher);

        var columns = HeaderCell.Matches(html).Count;

        Assert.NotEqual(0, columns);

        var rows = BodyRow.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            Assert.Equal(columns, Cell.Matches(row).Count);
        }

        Assert.DoesNotContain("dt-table-actions", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-row-actions", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Client)]
    [InlineData(UserRole.Admin)]
    public async Task The_actions_column_keeps_its_name_without_printing_it(UserRole role)
    {
        var html = await RenderAsync(role);

        var actions = ActionsHeader.Match(html);

        Assert.True(actions.Success, "The table has no actions heading.");
        Assert.Contains("dt-visually-hidden", actions.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("Дії", actions.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Client, "усе було чудово")]
    [InlineData(UserRole.Admin, "Тарас Шевченко")]
    public async Task The_table_this_role_is_shown_sits_inside_the_one_collapse_wrapper(
        UserRole role,
        string value)
    {
        var html = await RenderAsync(role);

        var body = PhoneLayoutTests.BodyOf(html, "dt-reviews");

        Assert.Contains("dt-table-scroll", body, StringComparison.Ordinal);
        Assert.Contains("dt-table-row", body, StringComparison.Ordinal);

        Assert.Contains(value, body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Client)]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Admin)]
    public async Task Every_cell_carries_its_own_name_for_the_phone_layout(UserRole role)
    {
        // Below the phone breakpoint the head is dropped, so every cell needs its own label naming its column.
        var html = await RenderAsync(role);

        var columns = HeaderCell.Matches(html)
            .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
            .ToArray();

        Assert.NotEmpty(columns);

        var rows = BodyRow.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var cells = Cell.Matches(row)
                .Select(match => match.Groups["body"].Value)
                .ToArray();

            Assert.Equal(columns.Length, cells.Length);

            for (var index = 0; index < cells.Length; index++)
            {
                var names = LabelSpan.Matches(cells[index])
                    .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
                    .ToArray();

                Assert.Equal(new[] { columns[index] }, names);
            }
        }
    }

    private static string Rule(string stylesheet, string selector)
    {
        var match = Regex.Match(
            stylesheet,
            Regex.Escape(selector) + @"\s*\{(?<body>[^}]*)\}",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, "_theme.scss declares no rule for " + selector + ".");

        return match.Groups["body"].Value;
    }

    private static string ColourCandidates(string html) =>
        Regex.Replace(html, @"[^#0-9a-fA-F]", " ", RegexOptions.None, TimeSpan.FromSeconds(5));

    internal static Task<string> RenderReviewsAsync() => RenderAsync(UserRole.Admin);

    private static Task<string> RenderAsync(
        UserRole role,
        IReadOnlyList<AssignedDeliverySummary>? deliveries = null,
        StubReviews? reviews = null,
        IReadOnlyList<AssignedDeliverySummary>? pagedDeliveries = null) =>
        ComponentRenderer.RenderAsync<ReviewsScreen>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller(role));
                services.AddSingleton<IReviewService>(reviews ?? new StubReviews());
                services.AddSingleton<IDeliveryService>(
                    new StubDeliveries(deliveries ?? Own, pagedDeliveries));
            });

    private static AssignedDeliverySummary Delivery(int id, DeliveryStatus status) =>
        new(
            id,
            new LocationView(new MapLocation(50.4501, 30.5234), null),
            new LocationView(new MapLocation(49.8397, 24.0297), null),
            "Одна палета",
            12.5m,
            null,
            null,
            null,
            status,
            Noon,
            false);

    // Static rendering writes `selected` onto the option matching the bound value.
    private static string SelectedOption(string html, string selectId)
    {
        var select = SelectBody(html, selectId);

        var selected = Regex.Matches(
                select,
                @"<option\s+value=""(?<value>[^""]*)""(?<rest>[^>]*)>",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5))
            .Where(match => match.Groups["rest"].Value.Contains("selected", StringComparison.Ordinal))
            .Select(match => match.Groups["value"].Value)
            .ToArray();

        return Assert.Single(selected);
    }

    private static string SelectBody(string html, string selectId)
    {
        var select = Regex.Match(
            html,
            @"<select[^>]*id=""" + Regex.Escape(selectId) + @"""[^>]*>(?<body>.*?)</select>",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));

        Assert.True(select.Success, "The screen rendered no select with id " + selectId + ".");

        return select.Groups["body"].Value;
    }

    private static string[] OptionValues(string html, string selectId) =>
    [
        .. Regex.Matches(
                SelectBody(html, selectId),
                @"<option\s+value=""(?<value>[^""]*)""",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["value"].Value),
    ];

    private sealed class StubCaller(UserRole role) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(1);

        public UserRole Role => role;

        public DriverId? DriverId => null;

        public ClientId? ClientId => new(3);
    }

    // Every write throws, so a render that called one fails loudly.
    private sealed class StubReviews(IReadOnlyList<AuthoredReviewSummary>? paged = null) : IReviewService
    {
        public Task<Paged<ReviewSummary>> ListAsync(
            ListReviewsQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<ReviewSummary>(All, query.Offset, query.Limit));

        public Task<Paged<AuthoredReviewSummary>> ListMineAsync(
            ListReviewsQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of(paged ?? Mine, query.Offset, query.Limit));

        public Task<IReadOnlyList<AuthoredReviewSummary>> ListAllMineAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AuthoredReviewSummary>>(Mine);

        public Task<AuthoredReviewSummary> CreateAsync(
            CreateReviewCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<AuthoredReviewSummary> UpdateAsync(
            int id,
            UpdateReviewCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<IReadOnlyList<DriverRating>> ListDriverRatingsAsync(
            IReadOnlyCollection<DriverId> driverIds,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reviews screen shows no driver ratings.");
    }

    private sealed class StubDeliveries(
        IReadOnlyList<AssignedDeliverySummary> deliveries,
        IReadOnlyList<AssignedDeliverySummary>? paged = null)
        : IDeliveryService
    {
        public Task<Paged<AssignedDeliverySummary>> ListMineAsync(
            ListDeliveriesQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of(paged ?? deliveries, query.Offset, query.Limit));

        public Task<IReadOnlyList<AssignedDeliverySummary>> ListAllMineAsync(CancellationToken cancellationToken) =>
            Task.FromResult(deliveries);

        public Task<Paged<DeliverySummary>> ListAsync(
            ListDeliveriesQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reviews screen never reads the dispatch board.");

        public Task<DeliverySummary> GetAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reviews screen never reads one delivery as dispatch.");

        public Task<AssignedDeliverySummary> GetMineAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reviews screen reads the list, not one row.");

        public Task<IReadOnlyList<DeliverySummary>> ListByIdsAsync(
            IReadOnlyCollection<int> ids,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The moderation list resolves its parties in the service.");

        public Task<DeliverySummary> CreateAsync(
            CreateDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<AssignedDeliverySummary> RequestAsync(
            RequestDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<DeliverySummary> UpdateAsync(
            int id,
            UpdateDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<TimelineEntryView> ChangeStatusAsync(
            int id,
            ChangeDeliveryStatusCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<TimelineEntryView> AddNoteAsync(
            int id,
            AddDeliveryNoteCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<IReadOnlyList<TimelineEntryView>> ListTimelineAsync(
            int id,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reviews screen shows no timeline.");

        public Task<IReadOnlyList<PlaceMatch>> SearchPlacesAsync(
            SearchPlacesQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reviews screen searches no addresses.");
    }
}
