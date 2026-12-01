using System.Text.RegularExpressions;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Drivers;
using DriveTrack.Application.Vehicles;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Drivers;
using DriveTrack.Web.Components.Pages.Vehicles;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

public class FleetScreenTests
{
    private const int HeldVehicleId = 5;

    private static readonly Regex HeaderCell = new(
        @"<th\b[^>]*>(?<body>.*?)</th>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Label = new(
        @"<label\b[^>]*>(?<body>.*?)</label>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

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

    private static readonly Regex Cell = new(
        @"<td\b[^>]*>(?<body>.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex ActionsCell = new(
        @"<td\b[^>]*class=""[^""]*\bdt-table-actions\b[^""]*""[^>]*>(?<body>.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // The value is optional: the renderer minimizes an empty attribute to a bare value, which is exactly
    // the "no vehicle" option.
    private static readonly Regex Option = new(
        @"<option\s+value(?:=""(?<value>[^""]*)"")?[^>]*>(?<body>.*?)</option>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public async Task The_roster_shows_a_drivers_standing_and_says_nothing_where_there_is_none()
    {
        var html = await RenderDriversAsync();

        // uk-UA uses a decimal comma.
        Assert.Contains(">4,5<", html, StringComparison.Ordinal);
        Assert.Contains("Немає оцінок", html, StringComparison.Ordinal);

        Assert.Contains("dt-rating dt-rating--favourable", html, StringComparison.Ordinal);
        Assert.Contains("dt-rating dt-rating--unrated", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-rating--unfavourable", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_driver_roster_renders_through_the_shared_table_and_names_each_vehicle()
    {
        var html = await RenderDriversAsync();

        Assert.Contains("dt-table-scroll", html, StringComparison.Ordinal);
        Assert.Contains("table-striped", html, StringComparison.Ordinal);

        Assert.Contains("Шевченко", html, StringComparison.Ordinal);
        Assert.Contains("Франко", html, StringComparison.Ordinal);
        Assert.Contains("taras@drivetrack.test", html, StringComparison.Ordinal);
        Assert.Contains("ВІ123456", html, StringComparison.Ordinal);

        Assert.Contains("Рено Мастер", html, StringComparison.Ordinal);
        Assert.Contains("АА1234ВВ", html, StringComparison.Ordinal);
        Assert.Contains("Без автомобіля", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_assignment_control_offers_only_free_vehicles_and_an_explicit_empty_choice()
    {
        var html = await RenderDriversAsync();
        var select = SelectBody(html, "driver-vehicle");

        var options = Option.Matches(select)
            .Select(match => (match.Groups["value"].Value, Text: SharedMarkup.TextOf(match.Groups["body"].Value)))
            .ToArray();

        Assert.NotEmpty(options);

        var empty = options[0];

        Assert.Equal(string.Empty, empty.Value);
        Assert.True(SharedMarkup.IsUkrainian(empty.Text), $"The empty choice reads '{empty.Text}'.");

        var offered = options.Skip(1).Select(option => option.Value).ToArray();

        Assert.Equal(new[] { "7", "9" }, offered);
        Assert.DoesNotContain(
            HeldVehicleId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            offered);
    }

    [Fact]
    public async Task The_roster_confirms_a_deletion_through_the_shared_prompt()
    {
        var html = await RenderDriversAsync();

        Assert.Contains("dt-confirm-accept", html, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-cancel", html, StringComparison.Ordinal);

        Assert.Contains("<dialog", html, StringComparison.Ordinal);
        Assert.Contains(@"aria-modal=""true""", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_fleet_screen_renders_its_rows_through_the_shared_table_and_prompt()
    {
        var html = await RenderVehiclesAsync();

        Assert.Contains("dt-table-scroll", html, StringComparison.Ordinal);
        Assert.Contains("Рено Мастер", html, StringComparison.Ordinal);
        Assert.Contains("АА1234ВВ", html, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-accept", html, StringComparison.Ordinal);
        Assert.Contains("<dialog", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_column_heading_and_field_label_is_Ukrainian(bool drivers)
    {
        var html = drivers ? await RenderDriversAsync() : await RenderVehiclesAsync();

        var texts = HeaderCell.Matches(html)
            .Concat(Label.Matches(html))
            .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
            .Where(text => text.Length > 0)
            .ToArray();

        Assert.NotEmpty(texts);

        var offenders = texts
            .Where(text => !SharedMarkup.IsUkrainian(text) || SharedMarkup.HasLatinWord(text))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public async Task The_vehicle_form_captures_the_mileage_and_the_maintenance_date()
    {
        var html = await RenderVehiclesAsync();

        Assert.Contains(@"id=""vehicle-mileage""", html, StringComparison.Ordinal);
        Assert.Contains(@"id=""vehicle-maintenance""", html, StringComparison.Ordinal);

        var headings = HeaderCell.Matches(html)
            .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
            .ToArray();

        Assert.Equal(4, headings.Length);
        Assert.DoesNotContain(headings, heading => heading.Contains("Пробіг", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_driver_form_offers_the_name_fields_FR37_names()
    {
        var html = await RenderDriversAsync();

        Assert.Contains(@"id=""driver-first-name""", html, StringComparison.Ordinal);
        Assert.Contains(@"id=""driver-last-name""", html, StringComparison.Ordinal);
        Assert.Contains(@"id=""driver-license-number""", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "dt-driver-create")]
    [InlineData(false, "dt-vehicle-create")]
    public async Task Each_screen_carries_a_heading_and_a_create_action(bool drivers, string hook)
    {
        // <h1>: FocusOnNavigate Selector="h1" in Routes.razor looks for one.
        var html = drivers ? await RenderDriversAsync() : await RenderVehiclesAsync();

        Assert.Contains("<h1", html, StringComparison.Ordinal);

        Assert.Contains("<svg", html, StringComparison.Ordinal);

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");

        var body = head.Groups["body"].Value;

        Assert.Contains("<h1", body, StringComparison.Ordinal);

        Assert.Contains(hook, body, StringComparison.Ordinal);
        Assert.Contains("btn-primary", body, StringComparison.Ordinal);

        Assert.DoesNotContain(@"type=""search""", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "dt-driver-edit", "dt-driver-delete")]
    [InlineData(false, "dt-vehicle-edit", "dt-vehicle-delete")]
    public async Task Every_row_action_carries_a_hook_and_sits_in_the_shared_actions_cell(
        bool drivers,
        string edit,
        string delete)
    {
        // DtDataTable right-aligns the trailing cell via `td.dt-table-actions`, so the cell must wear that class.
        var html = drivers ? await RenderDriversAsync() : await RenderVehiclesAsync();

        var cells = ActionsCell.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        Assert.NotEmpty(cells);

        foreach (var cell in cells)
        {
            Assert.Contains(edit, cell, StringComparison.Ordinal);
            Assert.Contains(delete, cell, StringComparison.Ordinal);
        }

        Assert.Equal(SharedMarkup.Occurrences(html, "dt-table-row"), cells.Length);
    }

    [Theory]
    [InlineData(true, "dt-driver-label")]
    [InlineData(false, "dt-vehicle-label")]
    public async Task Every_cell_carries_its_own_name_for_the_phone_layout(bool drivers, string label)
    {
        // Below the phone breakpoint the head is dropped, so every cell needs its own label naming its column.
        var html = drivers ? await RenderDriversAsync() : await RenderVehiclesAsync();

        var columns = HeaderCell.Matches(html)
            .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
            .ToArray();

        Assert.NotEmpty(columns);

        var rows = BodyRow.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        Assert.NotEmpty(rows);

        var span = LabelSpan(label);

        foreach (var row in rows)
        {
            var cells = Cell.Matches(row)
                .Select(match => match.Groups["body"].Value)
                .ToArray();

            Assert.Equal(columns.Length, cells.Length);

            for (var index = 0; index < cells.Length; index++)
            {
                var names = span.Matches(cells[index])
                    .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
                    .ToArray();

                Assert.Equal(new[] { columns[index] }, names);
            }
        }
    }

    private static Regex LabelSpan(string label) => new(
        $@"<span\b[^>]*class=""[^""]*\b{Regex.Escape(label)}\b[^""]*""[^>]*>(?<body>.*?)</span>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_actions_column_keeps_its_name_without_printing_it(bool drivers)
    {
        var html = drivers ? await RenderDriversAsync() : await RenderVehiclesAsync();

        var actions = ActionsHeader.Match(html);

        Assert.True(actions.Success, "The table has no actions heading.");
        Assert.Contains("dt-visually-hidden", actions.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("Дії", actions.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_screen_is_reserved_to_the_two_roles_that_run_dispatch(bool drivers)
    {
        var page = SharedMarkup.ReadComponent("Pages", drivers ? "DriversPage.razor" : "VehiclesPage.razor");

        Assert.Contains(
            "@attribute [Authorize(Roles = \"Dispatcher,Admin\")]",
            page,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_choices_are_the_free_vehicles_when_no_driver_is_being_edited()
    {
        var choices = Web.Components.Pages.Drivers.DriversPage.ChoicesFor(StubVehicleService.Free, driver: null);

        Assert.Equal(new[] { 7, 9 }, choices.Select(choice => choice.Id).ToArray());
    }

    [Fact]
    public void The_driver_being_edited_is_still_offered_the_vehicle_they_already_hold()
    {
        // A select whose value is not among its options reads back as null, which would silently release the vehicle.
        var choices = Web.Components.Pages.Drivers.DriversPage.ChoicesFor(
            StubVehicleService.Free,
            StubDriverService.WithVehicle);

        Assert.Equal(new[] { HeldVehicleId, 7, 9 }, choices.Select(choice => choice.Id).ToArray());

        var held = choices[0];

        Assert.Equal("Рено Мастер", held.Model);
        Assert.Equal("АА1234ВВ", held.LicensePlate);
    }

    [Fact]
    public void A_driver_holding_nothing_adds_no_choice_and_no_duplicate_is_ever_offered()
    {
        Assert.Equal(
            new[] { 7, 9 },
            Web.Components.Pages.Drivers.DriversPage
                .ChoicesFor(StubVehicleService.Free, StubDriverService.WithoutVehicle)
                .Select(choice => choice.Id)
                .ToArray());

        // A duplicate option is a select that cannot show which one is selected.
        var alreadyFree = StubDriverService.WithVehicle with { VehicleId = 7 };

        Assert.Equal(
            new[] { 7, 9 },
            Web.Components.Pages.Drivers.DriversPage
                .ChoicesFor(StubVehicleService.Free, alreadyFree)
                .Select(choice => choice.Id)
                .ToArray());
    }

    internal static Task<string> RenderDriversAsync() =>
        ComponentRenderer.RenderAsync<Web.Components.Pages.Drivers.DriversPage>(
            parameters: null,
            configureServices: Register);

    internal static Task<string> RenderVehiclesAsync() =>
        ComponentRenderer.RenderAsync<Web.Components.Pages.Vehicles.VehiclesPage>(
            parameters: null,
            configureServices: Register);

    private static void Register(IServiceCollection services)
    {
        services.AddSingleton<ICurrentUser>(new StubDispatcher());
        services.AddSingleton<IDriverService>(new StubDriverService());
        services.AddSingleton<IVehicleService>(new StubVehicleService());
    }

    private static string SelectBody(string html, string id)
    {
        var match = Regex.Match(
            html,
            $@"<select[^>]*\bid=""{Regex.Escape(id)}""[^>]*>(?<body>.*?)</select>",
            RegexOptions.Singleline | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, $"No <select> with id '{id}' in:{Environment.NewLine}{html}");

        return match.Groups["body"].Value;
    }

    private sealed class StubDispatcher : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(1);

        public UserRole Role => UserRole.Dispatcher;

        public DriverId? DriverId => null;

        public ClientId? ClientId => null;
    }

    private sealed class StubDriverService : IDriverService
    {
        internal static readonly DriverSummary WithVehicle = new(
            new DriverId(1),
            new UserId(10),
            "Тарас",
            "Шевченко",
            "taras@drivetrack.test",
            "ВІ123456",
            HeldVehicleId,
            "Рено Мастер",
            "АА1234ВВ",

            Rating: 4.5,
            ReviewCount: 2,

            OnDuty: true);

        internal static readonly DriverSummary WithoutVehicle = new(
            new DriverId(2),
            new UserId(11),
            "Іван",
            "Франко",
            "ivan@drivetrack.test",
            "ВІ654321",
            null,
            null,
            null,
            null,
            0,
            OnDuty: false);

        public Task<Paged<DriverSummary>> ListAsync(
            ListDriversQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<DriverSummary>([WithVehicle, WithoutVehicle], query.Offset, query.Limit));

        public Task<IReadOnlyList<DriverSummary>> ListAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DriverSummary>>([WithVehicle, WithoutVehicle]);

        public Task<DriverSummary> GetAsync(DriverId id, CancellationToken cancellationToken) =>
            Task.FromResult(WithVehicle);

        public Task<DriverSummary> CreateAsync(
            CreateDriverCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(WithVehicle);

        public Task<DriverSummary> UpdateAsync(
            DriverId id,
            UpdateDriverCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(WithVehicle);

        public Task DeleteAsync(DriverId id, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubVehicleService : IVehicleService
    {
        private static readonly VehicleSummary Held =
            new(HeldVehicleId, "Рено Мастер", "АА1234ВВ", 1200m, 42_000, new DateOnly(2026, 12, 1));

        internal static readonly VehicleSummary[] Free =
        [
            new(7, "Форд Транзіт", "ВС5678ЕЕ", 900m, 12_500, null),
            new(9, "Мерседес Спрінтер", "КА9012МН", 1500m, 88_000, new DateOnly(2027, 3, 15)),
        ];

        public Task<Paged<VehicleSummary>> ListAsync(
            ListVehiclesQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<VehicleSummary>([Held, .. Free], query.Offset, query.Limit));

        public Task<IReadOnlyList<VehicleSummary>> ListAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VehicleSummary>>([Held, .. Free]);

        public Task<IReadOnlyList<VehicleSummary>> ListUnassignedAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VehicleSummary>>(Free);

        public Task<VehicleSummary> GetAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult(Held);

        public Task<VehicleSummary> CreateAsync(
            CreateVehicleCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Held);

        public Task<VehicleSummary> UpdateAsync(
            int id,
            UpdateVehicleCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Held);

        public Task DeleteAsync(int id, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
