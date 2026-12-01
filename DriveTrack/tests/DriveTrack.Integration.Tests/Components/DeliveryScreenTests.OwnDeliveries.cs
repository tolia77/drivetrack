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
    public async Task The_own_deliveries_screen_names_no_counterparty_and_says_so_when_empty()
    {
        var html = await RenderMyDeliveriesAsync();

        Assert.DoesNotContain("Шевченко", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Петренко", html, StringComparison.Ordinal);
        Assert.Contains("Вам ще не призначено жодної доставки.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_own_deliveries_screen_still_renders_its_rows_and_marks_an_overdue_one()
    {
        var html = await RenderMyDeliveriesAsync(StubDeliveryService.Assigned);

        Assert.Contains("dt-table-scroll", html, StringComparison.Ordinal);
        Assert.Contains("Одна палета", html, StringComparison.Ordinal);
        Assert.Contains("Прострочено", html, StringComparison.Ordinal);
        Assert.Contains("У дорозі", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_own_deliveries_screen_is_the_six_columns_the_design_settles_on()
    {
        // Asserted as an ordered list, not a count: any six columns would satisfy a count.
        var html = await RenderMyDeliveriesAsync(StubDeliveryService.Assigned);

        var headings = HeaderCell.Matches(html)
            .Select(cell => Words(cell.Groups["body"].Value))
            .ToArray();

        Assert.Equal(
            ["Часове вікно", "Місце забирання", "Місце доставляння", "Вантаж", "Стан", "Дії"],
            headings);

        // The equal count rules out a second home for the overdue mark.
        var windows = WindowCell.Matches(html);

        Assert.NotEmpty(windows);

        var marked = windows.Count(cell =>
            cell.Groups["body"].Value.Contains("dt-badge--overdue", StringComparison.Ordinal));

        Assert.NotEqual(0, marked);
        Assert.Equal(marked, SharedMarkup.Occurrences(html, "dt-badge--overdue"));
    }

    [Fact]
    public async Task The_merged_package_cell_carries_all_three_facts_about_the_parcel()
    {
        // The notes are rendered nowhere else, so dropping this line would make them write-only.
        var html = await RenderMyDeliveriesAsync(
            [OwnRow(details: "Одна палета", notes: "Зателефонувати перед прибуттям")]);

        var package = PackageCell.Match(html);

        Assert.True(package.Success, "The screen renders no package cell.");

        var cell = package.Groups["body"].Value;

        Assert.Contains("Одна палета", cell, StringComparison.Ordinal);
        Assert.Contains("Зателефонувати перед прибуттям", cell, StringComparison.Ordinal);

        Assert.Contains(12.5m.ToString(Ukrainian) + " кг", Words(cell), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_request_action_stands_beside_the_heading_in_the_create_colour()
    {
        var html = await RenderMyDeliveriesAsync(role: UserRole.Client);

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");
        Assert.Contains("<h1", head.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("dt-delivery-request", head.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("btn-primary", head.Groups["body"].Value, StringComparison.Ordinal);

        var driver = PageHead.Match(await RenderMyDeliveriesAsync());

        Assert.True(driver.Success, "The screen has no heading row for a driver.");
        Assert.DoesNotContain("dt-delivery-request", driver.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_screen_asks_for_its_opening_view_and_draws_the_rows_in_the_order_they_came()
    {
        // The server orders; a screen that re-sorted the page would put these rows back in window order.
        var service = new StubDeliveryService(
        [
            OwnRow(id: 1, details: "Третя", windowLatest: Local(2026, 9, 19)),
            OwnRow(id: 2, details: "Перша", windowLatest: Local(2026, 9, 16)),
            OwnRow(id: 3, details: "Друга", windowLatest: Local(2026, 9, 17)),
        ]);

        var html = await RenderMyDeliveriesAsync(service: service);

        var asked = Assert.Single(service.AskedMine);

        Assert.Equal(0, asked.Offset);
        Assert.Equal(TableQuery.DefaultPageSize, asked.Limit);
        Assert.Equal(nameof(DeliverySort.Window), asked.Sort);
        Assert.False(asked.Descending);

        var rows = PackageCell.Matches(html)
            .Select(cell => cell.Groups["body"].Value)
            .ToArray();

        Assert.Equal(3, rows.Length);
        Assert.Contains("Третя", rows[0], StringComparison.Ordinal);
        Assert.Contains("Перша", rows[1], StringComparison.Ordinal);
        Assert.Contains("Друга", rows[2], StringComparison.Ordinal);

        Assert.Contains("1–3 з 3 доставок", html, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(WindowShapes))]
    public async Task The_own_deliveries_window_cell_says_which_bounds_it_has(
        DateTimeOffset? earliest,
        DateTimeOffset? latest,
        string expected)
    {
        var html = await RenderMyDeliveriesAsync([OwnRow(windowEarliest: earliest, windowLatest: latest)]);

        var cell = WindowCell.Match(html);

        Assert.True(cell.Success, "The screen renders no window cell.");

        Assert.Equal("Часове вікно " + expected, Words(cell.Groups["body"].Value));
    }

    [Fact]
    public async Task Two_of_the_own_deliveries_headings_are_sort_controls_and_one_claims_a_direction()
    {
        // Rendered: the ordering cases call Sort directly and the heading case strips tags, so neither would notice missing controls.
        var html = await RenderMyDeliveriesAsync(StubDeliveryService.Assigned);

        var sortable = HeaderCell.Matches(html)
            .Count(cell => cell.Groups["body"].Value.Contains("<button", StringComparison.Ordinal));

        Assert.Equal(2, sortable);
        Assert.Contains("dt-my-delivery-sort-window", html, StringComparison.Ordinal);
        Assert.Contains("dt-my-delivery-sort-status", html, StringComparison.Ordinal);

        Assert.Equal(1, SharedMarkup.Occurrences(html, @"aria-sort=""ascending"""));
        Assert.Equal(1, SharedMarkup.Occurrences(html, @"aria-sort=""none"""));

        var claiming = SortedHeader.Match(html);

        Assert.True(claiming.Success, "No heading claims a sort direction.");
        Assert.Contains("Часове вікно", claiming.Groups["body"].Value, StringComparison.Ordinal);

        Assert.Equal(1, SharedMarkup.Occurrences(html, AscendingGlyph));
        Assert.Equal(1, SharedMarkup.Occurrences(html, SortGlyph));
        Assert.Equal(0, SharedMarkup.Occurrences(html, DescendingGlyph));
    }
}
