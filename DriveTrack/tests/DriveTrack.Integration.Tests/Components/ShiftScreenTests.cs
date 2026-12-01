using System.Text.RegularExpressions;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Drivers;
using DriveTrack.Application.Shifts;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Shifts;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MyShiftsScreen = DriveTrack.Web.Components.Pages.Shifts.MyShiftsPage;
using ShiftsScreen = DriveTrack.Web.Components.Pages.Shifts.ShiftsPage;

namespace DriveTrack.Integration.Tests.Components;

/// <summary>Not authorization (IAccessGuard refuses regardless): only that a screen never offers an action that must fail.</summary>
public class ShiftScreenTests
{
    private static readonly DateTimeOffset Morning = new(2026, 9, 7, 8, 0, 0, TimeSpan.Zero);

    private static readonly Regex PageHead = new(
        @"<div\b[^>]*class=""[^""]*\bdt-page-head\b[^""]*""[^>]*>(?<body>.*?)</div>",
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

    private static readonly Regex LabelSpan = new(
        @"<span\b[^>]*class=""[^""]*\bdt-shift-label\b[^""]*""[^>]*>(?<body>.*?)</span>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex HeaderCell = new(
        @"<th\b[^>]*>(?<body>.*?)</th>",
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

    internal static readonly ShiftSummary[] Roster =
    [
        new(1, new DriverId(1), "Тарас Шевченко", Morning, null, true),
        new(2, new DriverId(2), "Олег Коваль", Morning.AddDays(-1), Morning.AddHours(-16), false),
    ];

    [Fact]
    public void Each_screen_is_routed_to_the_roles_that_have_one()
    {
        // Driver-only personal screen: a dispatcher's scope would show the whole roster under "my shifts".
        Assert.Contains(
            @"@attribute [Authorize(Roles = ""Dispatcher,Admin"")]",
            SharedMarkup.ReadComponent("Pages", "Shifts", "ShiftsPage.razor"),
            StringComparison.Ordinal);

        Assert.Contains(
            @"@attribute [Authorize(Roles = ""Driver"")]",
            SharedMarkup.ReadComponent("Pages", "Shifts", "MyShiftsPage.razor"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_roster_screen_names_every_drivers_shift_and_labels_its_state()
    {
        var html = await RenderRosterAsync();

        Assert.Equal(Roster.Length, SharedMarkup.Occurrences(html, "dt-table-row"));

        Assert.Contains("Тарас Шевченко", html, StringComparison.Ordinal);
        Assert.Contains("Олег Коваль", html, StringComparison.Ordinal);

        // Shape as well as fill comes from .dt-status--*, so the states differ without relying on colour.
        Assert.Contains("dt-status dt-status--running", html, StringComparison.Ordinal);
        Assert.Contains("dt-status dt-status--finished", html, StringComparison.Ordinal);
        Assert.DoesNotContain("text-bg-", html, StringComparison.Ordinal);

        // Shift-state words, not on-duty words: a finished row must not claim a driver is on shift now.
        Assert.Contains("Відкрита", html, StringComparison.Ordinal);
        Assert.Contains("Завершена", html, StringComparison.Ordinal);

        Assert.Contains("Триває", html, StringComparison.Ordinal);

        Assert.Contains("dt-shift-edit", html, StringComparison.Ordinal);
        Assert.Contains("dt-shift-delete", html, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-accept", html, StringComparison.Ordinal);

        // Going on duty is the driver's own act, stamped by the server clock; dispatch records windows instead.
        Assert.DoesNotContain("dt-shift-start", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-shift-end", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_roster_form_offers_a_driver_a_start_and_an_end()
    {
        var html = await RenderRosterAsync();

        Assert.Contains(@"id=""shift-driver""", html, StringComparison.Ordinal);
        Assert.Contains(@"id=""shift-started-at""", html, StringComparison.Ordinal);
        Assert.Contains(@"id=""shift-ended-at""", html, StringComparison.Ordinal);

        Assert.Equal(2, SharedMarkup.Occurrences(html, @"type=""datetime-local"""));

        Assert.Contains("Завершену зміну відновити не можна", html, StringComparison.Ordinal);

        // Asserted per option: both words appear somewhere whatever the pairing, so only this tells them apart.
        var options = Regex.Matches(
                html,
                @"<option\b[^>]*>(?<body>.*?)</option>",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5))
            .Select(match => System.Net.WebUtility.HtmlDecode(match.Groups["body"].Value).Trim())
            .ToArray();

        Assert.Contains("Тарас Шевченко — На зміні", options);
        Assert.Contains("Олег Коваль — Не на зміні", options);
    }

    [Fact]
    public async Task A_driver_on_duty_is_offered_the_way_off_it_and_not_the_way_on()
    {
        var html = await RenderOwnAsync(Roster);

        Assert.Contains("dt-shift-end", html, StringComparison.Ordinal);
        Assert.Contains("Завершити зміну", html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-shift-start", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_driver_on_duty_is_offered_the_way_off_it_from_a_page_that_does_not_hold_the_open_shift()
    {
        IReadOnlyList<ShiftSummary> history =
        [
            Roster[0],
            .. Enumerable.Range(1, 12).Select(day => new ShiftSummary(
                10 + day,
                new DriverId(1),
                "Тарас Шевченко",
                Morning.AddDays(-day),
                Morning.AddDays(-day).AddHours(8),
                false)),
        ];

        var html = await RenderOwnAsync(history, "my-shifts?page=2");

        Assert.Contains("11–13 з 13 змін", html, StringComparison.Ordinal);
        Assert.Contains("dt-shift-end", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-shift-start", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_driver_who_is_off_duty_is_offered_the_way_on()
    {
        var html = await RenderOwnAsync([Roster[1]]);

        Assert.Contains("dt-shift-start", html, StringComparison.Ordinal);
        Assert.Contains("Почати зміну", html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-shift-end", html, StringComparison.Ordinal);

        Assert.Contains("Не на зміні", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_driver_sees_no_driver_column_at_all()
    {
        var html = await RenderOwnAsync(Roster);

        // The stub returns another driver's rows, as an unnarrowed service would.
        Assert.DoesNotContain("Олег Коваль", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Тарас Шевченко", html, StringComparison.Ordinal);

        Assert.Contains("dt-shift-edit", html, StringComparison.Ordinal);
        Assert.Contains("dt-shift-delete", html, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-accept", html, StringComparison.Ordinal);

        Assert.Contains("На зміні", html, StringComparison.Ordinal);
        Assert.Contains("Завершена", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_roster_screens_title_and_create_action_share_one_heading_row()
    {
        var html = await RenderRosterAsync();

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");

        var body = head.Groups["body"].Value;

        Assert.Contains("<h1", body, StringComparison.Ordinal);
        Assert.Contains("dt-shift-create", body, StringComparison.Ordinal);
        Assert.Contains("btn-primary", body, StringComparison.Ordinal);
        Assert.DoesNotContain(@"type=""search""", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_personal_screens_heading_row_carries_the_duty_badge_and_the_one_transition()
    {
        var onDuty = PageHead.Match(await RenderOwnAsync(Roster));

        Assert.True(onDuty.Success, "The screen has no heading row.");

        var open = onDuty.Groups["body"].Value;

        Assert.Contains("<h1", open, StringComparison.Ordinal);

        // A DtBadge, not a ShiftStateLabel: the on-duty and shift-state vocabularies must not converge.
        Assert.Contains("dt-badge", open, StringComparison.Ordinal);
        Assert.Contains("На зміні", open, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-status", open, StringComparison.Ordinal);

        Assert.Contains("dt-shift-end", open, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-shift-start", open, StringComparison.Ordinal);

        var offDuty = PageHead.Match(await RenderOwnAsync([Roster[1]]));

        Assert.True(offDuty.Success, "The screen has no heading row for a driver off duty.");

        var closed = offDuty.Groups["body"].Value;

        Assert.Contains("Не на зміні", closed, StringComparison.Ordinal);
        Assert.Contains("dt-shift-start", closed, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-shift-end", closed, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_row_action_sits_in_the_shared_actions_cell(bool roster)
    {
        // DtDataTable right-aligns only td.dt-table-actions (via ::deep), so the cell must wear that class.
        var html = roster ? await RenderRosterAsync() : await RenderOwnAsync(Roster);

        var cells = ActionsCell.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        // NotEmpty first: 0 == 0 would pass for a screen with no rows.
        Assert.NotEmpty(cells);

        Assert.Equal(SharedMarkup.Occurrences(html, "dt-table-row"), cells.Length);

        foreach (var cell in cells)
        {
            Assert.Contains("dt-shift-edit", cell, StringComparison.Ordinal);
            Assert.Contains("dt-shift-delete", cell, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("dt-row-actions", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_cell_carries_its_own_name_for_the_phone_layout(bool roster)
    {
        // On phones the thead is dropped (block layout loses table roles), so each cell must carry
        // exactly its own column's label.
        var html = roster ? await RenderRosterAsync() : await RenderOwnAsync(Roster);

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_actions_column_keeps_its_name_without_printing_it(bool roster)
    {
        var html = roster ? await RenderRosterAsync() : await RenderOwnAsync(Roster);

        var actions = ActionsHeader.Match(html);

        Assert.True(actions.Success, "The table has no actions heading.");
        Assert.Contains("dt-visually-hidden", actions.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("Дії", actions.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_action_on_both_screens_carries_an_icon_beside_its_text()
    {
        foreach (var html in new[] { await RenderRosterAsync(), await RenderOwnAsync(Roster) })
        {
            var bare = Regex.Matches(
                    html,
                    @"<button\b[^>]*>(?<body>.*?)</button>",
                    RegexOptions.Singleline,
                    TimeSpan.FromSeconds(5))
                .Select(match => match.Groups["body"].Value)
                .Where(body => !body.Contains("<svg", StringComparison.Ordinal))
                .ToArray();

            Assert.Empty(bare);
        }
    }

    [Fact]
    public async Task Nothing_on_either_screen_is_written_in_English()
    {
        // Rendered, so a resource that resolves to its key or to English is caught.
        foreach (var html in new[]
                 {
                     await RenderRosterAsync(),
                     await RenderOwnAsync(Roster),
                     await RenderOwnAsync([Roster[1]]),
                 })
        {
            var text = Regex.Replace(
                html,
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

    internal static Task<string> RenderRosterAsync() =>
        ComponentRenderer.RenderAsync<ShiftsScreen>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller(UserRole.Dispatcher, null));
                services.AddSingleton<IShiftService>(new StubShifts(Roster));
                services.AddSingleton<IDriverService>(new StubDrivers());

                // The form opens on the injected clock's instant.
                services.AddSingleton(TimeProvider.System);
            });

    internal static Task<string> RenderOwnAsync(IReadOnlyList<ShiftSummary> shifts, string? address = null) =>
        ComponentRenderer.RenderAsync<MyShiftsScreen>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(
                    new StubCaller(UserRole.Driver, new DriverId(1)));
                services.AddSingleton<IShiftService>(new StubShifts(shifts));

                if (address is not null)
                {
                    services.AddSupplyValueFromQueryProvider();
                    services.AddSingleton<NavigationManager>(new ComponentRenderer.RecordingNavigationManager(address));
                }
            });

    private sealed class StubCaller(UserRole role, DriverId? driverId) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(1);

        public UserRole Role => role;

        public DriverId? DriverId => driverId;

        public ClientId? ClientId => null;
    }

    /// <summary>Writes throw, so a screen calling one during render fails loudly.</summary>
    private sealed class StubShifts(IReadOnlyList<ShiftSummary> shifts) : IShiftService
    {
        public Task<Paged<ShiftSummary>> ListAsync(
            ListShiftsQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of(
                query.OpenOnly ? [.. shifts.Where(shift => shift.IsOpen)] : shifts,
                query.Offset,
                query.Limit));

        public Task<ShiftSummary> GetAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The shift screens read the list, not one row.");

        public Task<ShiftSummary> StartAsync(
            StartShiftCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<ShiftSummary> EndAsync(
            EndShiftCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<ShiftSummary> CreateAsync(
            CreateShiftCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<ShiftSummary> UpdateAsync(
            int id,
            UpdateShiftCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<IReadOnlyList<DriverId>> ListOnDutyDriverIdsAsync(
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The shift screens read the rows, not the on-duty feed.");
    }

    private sealed class StubDrivers : IDriverService
    {
        private static readonly DriverSummary[] Drivers =
        [
            new(
                new DriverId(1),
                new UserId(10),
                "Тарас",
                "Шевченко",
                "taras@drivetrack.test",
                "ВІ123456",
                VehicleId: null,
                VehicleModel: null,
                VehicleLicensePlate: null,
                Rating: null,
                ReviewCount: 0,
                OnDuty: true),
            new(
                new DriverId(2),
                new UserId(11),
                "Олег",
                "Коваль",
                "oleh@drivetrack.test",
                "ВІ654321",
                VehicleId: null,
                VehicleModel: null,
                VehicleLicensePlate: null,
                Rating: null,
                ReviewCount: 0,
                OnDuty: false),
        ];

        public Task<Paged<DriverSummary>> ListAsync(
            ListDriversQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<DriverSummary>(Drivers, query.Offset, query.Limit));

        public Task<IReadOnlyList<DriverSummary>> ListAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DriverSummary>>(Drivers);

        public Task<DriverSummary> GetAsync(DriverId id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The shift screens read the roster, not one driver.");

        public Task<DriverSummary> CreateAsync(
            CreateDriverCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<DriverSummary> UpdateAsync(
            DriverId id,
            UpdateDriverCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task DeleteAsync(DriverId id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");
    }
}
