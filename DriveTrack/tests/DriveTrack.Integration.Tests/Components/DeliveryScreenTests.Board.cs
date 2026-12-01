using System.Globalization;
using System.Text.RegularExpressions;
using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Drivers;
using DriveTrack.Application.Vehicles;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Failures;
using DriveTrack.Web.Components.Pages.Deliveries;
using DriveTrack.Web.Components.Shared.DesignSystem;
using DriveTrack.Web.Components.Shared.Display;
using DriveTrack.Web.Components.Shared.Screens;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using DeliveryFilter = DriveTrack.Web.Components.Pages.Deliveries.DeliveriesPage.DeliveryFilter;
using DeliveryForm = DriveTrack.Web.Components.Pages.Deliveries.DeliveryFormDialog.DeliveryForm;
using RequestForm = DriveTrack.Web.Components.Pages.Deliveries.MyDeliveriesPage.RequestForm;

namespace DriveTrack.Integration.Tests.Components;

public partial class DeliveryScreenTests
{
    [Fact]
    public async Task The_dispatch_board_offers_every_filter_and_a_single_reset()
    {
        var html = await RenderDeliveriesAsync(UserRole.Dispatcher);

        foreach (var id in new[]
                 {
                     "delivery-filter-driver",
                     "delivery-filter-client",
                     "delivery-filter-pickup",
                     "delivery-filter-dropoff",
                     "delivery-filter-status",
                     "delivery-filter-created-from",
                     "delivery-filter-created-to",
                     "delivery-filter-overdue",
                 })
        {
            Assert.Contains($@"id=""{id}""", html, StringComparison.Ordinal);
        }

        // Dropped with their columns: the board filters only by what it shows.
        Assert.DoesNotContain("delivery-filter-details", html, StringComparison.Ordinal);
        Assert.DoesNotContain("delivery-filter-notes", html, StringComparison.Ordinal);

        var filters = html[FilterPanel.Match(html).Index..html.IndexOf("</form>", StringComparison.Ordinal)];

        Assert.DoesNotContain("Опис вантажу", filters, StringComparison.Ordinal);
        Assert.DoesNotContain("Примітки", filters, StringComparison.Ordinal);

        Assert.Contains("Скинути фільтри", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_board_says_so_and_offers_nothing_there_is_no_way_out_of()
    {
        // Static rendering cannot type into a filter, so only the no-deliveries case is reachable.
        var html = await RenderDeliveriesAsync(UserRole.Dispatcher, board: []);

        Assert.Contains("dt-table-empty", html, StringComparison.Ordinal);
        Assert.Contains("Ще немає жодної доставки.", html, StringComparison.Ordinal);

        // By hook, not words: the filter panel's reset has the same text.
        Assert.DoesNotContain("dt-delivery-empty-reset", html, StringComparison.Ordinal);

        Assert.Contains("dt-delivery-filters-reset", html, StringComparison.Ordinal);

        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-row"));
        Assert.DoesNotContain("dt-table-note", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_filters_are_one_named_group_and_the_create_action_sits_with_the_heading()
    {
        var html = await RenderDeliveriesAsync(UserRole.Dispatcher);

        var panel = FilterPanel.Match(html);

        Assert.True(panel.Success, "The filters are not a form carrying the card surface.");
        Assert.Contains(@"aria-label=""Фільтри""", panel.Value, StringComparison.Ordinal);

        var group = html[panel.Index..html.IndexOf("</form>", panel.Index, StringComparison.Ordinal)];

        Assert.Contains(@"id=""delivery-filter-driver""", group, StringComparison.Ordinal);
        Assert.Contains(@"id=""delivery-filter-overdue""", group, StringComparison.Ordinal);
        Assert.Contains("dt-delivery-filters-reset", group, StringComparison.Ordinal);

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");
        Assert.Contains("dt-delivery-create", head.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("<h1", head.Groups["body"].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-delivery-filters-reset", head.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_actions_column_keeps_its_name_without_printing_it()
    {
        var html = await RenderDeliveriesAsync(UserRole.Dispatcher);

        var actions = ActionsHeader.Match(html);

        Assert.True(actions.Success, "The table has no actions heading.");
        Assert.Contains("dt-visually-hidden", actions.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("Дії", actions.Groups["body"].Value, StringComparison.Ordinal);

        Assert.DoesNotContain("<button", actions.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_column_heading_is_a_sort_control()
    {
        var html = await RenderDeliveriesAsync(UserRole.Dispatcher);

        var sortable = HeaderCell.Matches(html)
            .Count(cell => cell.Groups["body"].Value.Contains("<button", StringComparison.Ordinal));

        // Window, driver, customer and status; the route and the link column are not sort controls.
        Assert.Equal(4, sortable);

        Assert.Equal(1, SharedMarkup.Occurrences(html, @"aria-sort=""ascending"""));
        Assert.Equal(3, SharedMarkup.Occurrences(html, @"aria-sort=""none"""));

        // Asserted on the drawn path, not the enum member, so a member wired to the wrong path fails.
        Assert.Equal(3, SharedMarkup.Occurrences(html, SortGlyph));
        Assert.Equal(1, SharedMarkup.Occurrences(html, AscendingGlyph));
        Assert.Equal(0, SharedMarkup.Occurrences(html, DescendingGlyph));

        var claiming = SortedHeader.Match(html);

        Assert.True(claiming.Success, "No heading claims a sort direction.");
        Assert.Contains("Часове вікно", claiming.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains(AscendingGlyph, claiming.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(WindowShapes))]
    public async Task The_window_cell_says_which_bounds_it_has(
        DateTimeOffset? earliest,
        DateTimeOffset? latest,
        string expected)
    {
        // Read off the rendered cell: the direction word is in markup and the figures in the method.
        var html = await RenderDeliveriesAsync(
            UserRole.Dispatcher,
            board: [Row(windowEarliest: earliest, windowLatest: latest)]);

        var cell = WindowCell.Match(html);

        Assert.True(cell.Success, "The board renders no window cell.");

        Assert.Equal("Часове вікно " + expected, Words(cell.Groups["body"].Value));
    }

    // Figures are formatted as the screen formats them (local time, current culture), so the cases
    // hold in any time zone.
    public static TheoryData<DateTimeOffset?, DateTimeOffset?, string> WindowShapes()
    {
        var morning = Local(2026, 9, 17).AddHours(-3);
        var noon = Local(2026, 9, 17);
        var overnight = Local(2026, 9, 18).AddHours(-1);

        return new TheoryData<DateTimeOffset?, DateTimeOffset?, string>
        {
            { morning, noon, Moment(morning) + " – " + Time(noon) },

            { noon, overnight, Moment(noon) + " – " + Moment(overnight) },

            { morning, null, "з " + Moment(morning) },
            { null, noon, "до " + Moment(noon) },

            { null, null, "—" },
        };
    }

    [Fact]
    public async Task The_overdue_mark_rides_in_the_window_cell_rather_than_a_column_of_its_own()
    {
        var html = await RenderDeliveriesAsync(UserRole.Dispatcher);

        // Matched on the class token: the scoped stylesheet adds an attribute after the class.
        var windows = WindowCell.Matches(html);

        Assert.NotEmpty(windows);

        var marked = windows.Count(cell =>
            cell.Groups["body"].Value.Contains("dt-badge--overdue", StringComparison.Ordinal));

        Assert.NotEqual(0, marked);

        Assert.Equal(marked, SharedMarkup.Occurrences(html, "dt-badge--overdue"));
    }

    [Fact]
    public void The_sorted_heading_draws_a_different_glyph_for_each_direction()
    {
        // A fresh board is always ascending, so the descending glyph is only reachable here.
        var ascending = SortHeading.Glyph(sorted: true, descending: false);
        var descending = SortHeading.Glyph(sorted: true, descending: true);

        Assert.NotEqual(ascending, descending);
        Assert.Equal(IconName.SortAscending, ascending);
        Assert.Equal(IconName.SortDescending, descending);

        Assert.Equal(IconName.Sort, SortHeading.Glyph(sorted: false, descending: false));
        Assert.Equal(IconName.Sort, SortHeading.Glyph(sorted: false, descending: true));

        Assert.Equal("ascending", SortHeading.State(sorted: true, descending: false));
        Assert.Equal("descending", SortHeading.State(sorted: true, descending: true));
        Assert.Equal("none", SortHeading.State(sorted: false, descending: true));
    }

    [Fact]
    public void Each_heading_sorts_the_column_it_is_labelled_with()
    {
        // Read from source: the rendered markup carries no trace of which column a click sorts by.
        var page = SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveriesPage.razor");

        // The slim table sorts only the columns it shows; DeliverySort itself keeps every member for the API.
        var expected = new Dictionary<DeliverySort, string>
        {
            // The window reuses the existing DeliveryWindow key rather than its member name.
            [DeliverySort.Window] = "DeliveryWindow",
            [DeliverySort.Driver] = "Driver",
            [DeliverySort.Client] = "Client",
            [DeliverySort.Status] = "Status",
        };

        var wired = new Dictionary<DeliverySort, string>();

        foreach (Match cell in HeaderCell.Matches(page))
        {
            var body = cell.Groups["body"].Value;

            var column = Regex.Match(
                body,
                @"SortHandler\(DeliverySort\.(?<name>[A-Za-z]+)\)",
                RegexOptions.None,
                TimeSpan.FromSeconds(5));

            if (!column.Success)
            {
                continue;
            }

            var key = Regex.Match(
                body,
                @"Localizer\[""(?<key>[^""]+)""\]",
                RegexOptions.None,
                TimeSpan.FromSeconds(5));

            Assert.True(key.Success, $"The '{column.Groups["name"].Value}' heading renders no label.");

            wired[Enum.Parse<DeliverySort>(column.Groups["name"].Value)] = key.Groups["key"].Value;
        }

        Assert.Equal(expected, wired);
    }

    [Fact]
    public async Task The_dispatch_board_asks_for_its_opening_view_with_no_filter_set()
    {
        var service = new StubDeliveryService();

        await RenderDeliveriesAsync(UserRole.Dispatcher, service: service);

        var asked = Assert.Single(service.AskedBoard);

        Assert.Equal(new ListDeliveriesQuery(0, TableQuery.DefaultPageSize, nameof(DeliverySort.Window), false), asked);
    }

    [Fact]
    public async Task An_address_carrying_every_filter_asks_for_all_of_them_and_a_sort_keeps_them()
    {
        // details= and notes= are an old bookmark's: the board no longer filters by them, so the query it asks
        // for carries neither. PagedScreen keeps parameters it does not own in the address, so they ride along unused.
        const string address =
            "deliveries?page=2&size=25&sort=Status&desc=true"
            + "&driver=%D0%BA%D0%BE%D0%B2&client=%D0%BF%D0%B5%D1%82&pickup=%D1%85%D1%80%D0%B5%D1%89"
            + "&dropoff=%D1%80%D0%B8%D0%BD%D0%BE%D0%BA&details=%D0%BF%D0%B0%D0%BB%D0%B5%D1%82"
            + "&notes=%D0%B4%D0%B7%D0%B2%D0%BE%D0%BD%D0%B8%D1%82%D0%B8&status=InTransit"
            + "&from=2026-09-01&to=2026-09-30&overdue=true";

        var service = new StubDeliveryService();
        var navigation = new ComponentRenderer.RecordingNavigationManager(address);

        await ComponentRenderer.RenderThenAsync<ProbeBoard>(
            services =>
            {
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton<NavigationManager>(navigation);
                services.AddSingleton<ICurrentUser>(new StubCaller(UserRole.Dispatcher));
                services.AddSingleton<IDeliveryService>(service);
                services.AddSingleton<IDriverService>(new StubDriverService());
                services.AddSingleton<IVehicleService>(new StubVehicleService());
                services.AddSingleton<IClientAdministrationService>(new StubClientRoster());
            },
            _ => ProbeBoard.Last!.SortAsync(DeliverySort.Driver));

        Assert.Equal(
            new ListDeliveriesQuery(
                25,
                25,
                nameof(DeliverySort.Status),
                true,
                "ков",
                "пет",
                "хрещ",
                "ринок",
                null,
                null,
                DeliveryStatus.InTransit,
                new DateOnly(2026, 9, 1),
                new DateOnly(2026, 9, 30),
                true),
            service.AskedBoard[0]);

        Assert.Equal(
            service.AskedBoard[0] with { Offset = 0, Sort = nameof(DeliverySort.Driver), Descending = false },
            service.AskedBoard[^1]);

        // The stub board holds two rows, so page two falls back to page one first; the sort's
        // address is the last one written.
        var written = Uri.UnescapeDataString(navigation.Visited[^1]);

        foreach (var part in new[]
                 {
                     "size=25", "sort=Driver", "driver=ков", "client=пет", "pickup=хрещ", "dropoff=ринок",
                     "status=InTransit", "from=2026-09-01", "to=2026-09-30",
                     "overdue=true",
                 })
        {
            Assert.Contains(part, written, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("page=", written, StringComparison.Ordinal);
        Assert.DoesNotContain("desc=", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_address_sorting_by_a_column_the_table_no_longer_shows_falls_back_to_the_window()
    {
        var service = new StubDeliveryService();
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries?sort=CreatedAt");

        await ComponentRenderer.RenderThenAsync<ProbeBoard>(
            services =>
            {
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton<NavigationManager>(navigation);
                services.AddSingleton<ICurrentUser>(new StubCaller(UserRole.Dispatcher));
                services.AddSingleton<IDeliveryService>(service);
                services.AddSingleton<IDriverService>(new StubDriverService());
                services.AddSingleton<IVehicleService>(new StubVehicleService());
                services.AddSingleton<IClientAdministrationService>(new StubClientRoster());
            },
            _ => Task.CompletedTask);

        Assert.Equal(nameof(DeliverySort.Window), Assert.Single(service.AskedBoard).Sort);
    }

    [Fact]
    public async Task The_slim_board_shows_no_package_notes_or_created_column_and_no_row_action_but_the_link()
    {
        var html = await RenderDeliveriesAsync(UserRole.Admin);

        var headings = HeaderCell.Matches(html)
            .Select(match => Words(match.Groups["body"].Value))
            .ToArray();

        Assert.Equal(["Часове вікно", "Водій", "Замовник", "Маршрут", "Стан", "Дії"], headings);

        // The rows' own values: the stub's package and note, and the created moment, are nowhere on the board.
        Assert.DoesNotContain("Одна палета", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Дві коробки", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Подзвонити", html, StringComparison.Ordinal);

        foreach (var hook in new[]
                 {
                     "dt-delivery-timeline", "dt-proof-open", "dt-delivery-edit", "dt-delivery-delete",
                     "dt-confirm-accept",
                 })
        {
            Assert.DoesNotContain(hook, html, StringComparison.Ordinal);
        }

        // Each row leads to its own details page.
        Assert.Contains(@"href=""deliveries/1""", html, StringComparison.Ordinal);
        Assert.Contains(@"href=""deliveries/2""", html, StringComparison.Ordinal);
        Assert.Equal(2, SharedMarkup.Occurrences(html, "dt-delivery-open"));

        // One visible word for every row, told apart by the delivery's name hidden inside the link.
        var links = Regex.Matches(
                html,
                @"<a\b[^>]*class=""dt-delivery-open""[^>]*>(?<body>.*?)</a>",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        Assert.Equal(2, links.Length);
        Assert.Equal(["Відкрити Доставка №1", "Відкрити Доставка №2"], links.Select(Words).ToArray());
        Assert.All(links, link => Assert.Contains(@"<span class=""dt-visually-hidden""", link, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_long_address_is_one_cut_line_on_the_board_with_the_whole_of_it_in_the_title()
    {
        const string address =
            "Ощадбанк, 28/2, вулиця Михайла Грушевського, Урядовий квартал, Липки, Печерський район, Київ, 01008, Україна";

        var row = Row() with
        {
            Dropoff = new LocationView(new MapLocation(50.4470, 30.5370), address),
        };

        var html = await RenderDeliveriesAsync(UserRole.Dispatcher, board: [row]);

        var end = Regex.Match(
            html,
            @"<span\b[^>]*class=""[^""]*\bdt-delivery-dropoff\b[^""]*""[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(end.Success, "The route cell renders no drop-off line.");
        Assert.Contains($@"title=""{address}""", end.Value, StringComparison.Ordinal);
        Assert.Contains("dt-route__addr", html, StringComparison.Ordinal);

        // The cut is the stylesheet's: one line, an ellipsis, never wrapping.
        var css = SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveriesPage.razor.css");
        var rule = css[css.IndexOf(".dt-deliveries .dt-route__addr", StringComparison.Ordinal)..];
        rule = rule[..rule.IndexOf('}', StringComparison.Ordinal)];

        Assert.Contains("text-overflow: ellipsis;", rule, StringComparison.Ordinal);
        Assert.Contains("white-space: nowrap;", rule, StringComparison.Ordinal);
        Assert.Contains("overflow: hidden;", rule, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_created_delivery_makes_the_board_read_again_and_a_refused_one_does_not()
    {
        var saved = new StubDeliveryService();
        var refused = new StubDeliveryService { RefuseWrites = true };

        foreach (var service in new[] { saved, refused })
        {
            await ComponentRenderer.RenderThenAsync<ProbeBoard>(
                services =>
                {
                    services.AddSupplyValueFromQueryProvider();
                    services.AddSingleton<ICurrentUser>(new StubCaller(UserRole.Dispatcher));
                    services.AddSingleton<IDeliveryService>(service);
                    services.AddSingleton<IDriverService>(new StubDriverService());
                    services.AddSingleton<IVehicleService>(new StubVehicleService());
                    services.AddSingleton<IClientAdministrationService>(new StubClientRoster());
                },
                _ => ProbeBoard.Last!.SaveFormAsync());
        }

        Assert.Equal(1, saved.Created);
        Assert.Equal(2, saved.AskedBoard.Count);

        Assert.Equal(0, refused.Created);
        Assert.Single(refused.AskedBoard);
    }
}
