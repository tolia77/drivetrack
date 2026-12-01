using System.Globalization;
using System.Net;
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
using DeliveryForm = DriveTrack.Web.Components.Pages.Deliveries.DeliveryFormPage.DeliveryForm;
using RequestForm = DriveTrack.Web.Components.Pages.Deliveries.MyDeliveriesPage.RequestForm;

namespace DriveTrack.Integration.Tests.Components;

/// <summary>Static rendering: no OnAfterRenderAsync and no events. Sort and filter rules are tested in DeliveryListTests.</summary>
public partial class DeliveryScreenTests
{
    private static readonly DateTimeOffset Noon = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    private static readonly Regex HeaderCell = new(
        @"<th\b[^>]*>(?<body>.*?)</th>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex PickerRow = new(
        @"class=""row g-4\b[^""]*""",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Column = new(
        @"class=""[^""]*\bcol-lg-6\b[^""]*""",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly string[] Stems = ["pickup", "dropoff", "request-pickup", "request-dropoff"];

    /// <summary>Deliberately not a caption the screens use, so a picker captioning itself would fail.</summary>
    private const string PickerLabel = "Підпис для перевірки";

    private static readonly Regex Picker = new(
        @"<DtLocationPicker\b(?<attributes>[^>]*)>",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    /// <summary>SVG paths as Icon.razor draws them: the unsorted pair, then ascending and descending.</summary>
    private const string SortGlyph = "M8 10l4-4 4 4M8 14l4 4 4-4";

    private const string AscendingGlyph = "M7 14l5-5 5 5";

    private const string DescendingGlyph = "M7 10l5 5 5-5";

    private static readonly Regex SortedHeader = new(
        @"<th\b[^>]*aria-sort=""ascending""[^>]*>(?<body>.*?)</th>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex ActionsHeader = new(
        @"<th\b[^>]*class=""[^""]*\bdt-table-actions\b[^""]*""[^>]*>(?<body>.*?)</th>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex WindowCell = new(
        @"<td\b[^>]*class=""[^""]*\bdt-table-window\b[^""]*""[^>]*>(?<body>.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex PackageCell = new(
        @"<td\b[^>]*class=""[^""]*\bdt-my-delivery-package\b[^""]*""[^>]*>(?<body>.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex FilterPanel = new(
        @"<form\b[^>]*class=""[^""]*\bdt-filters\b[^""]*""[^>]*>",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex PageHead = new(
        @"<div\b[^>]*class=""[^""]*\bdt-page-head\b[^""]*""[^>]*>(?<body>.*?)</div>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Label = new(
        @"<label\b[^>]*>(?<body>.*?)</label>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_column_heading_and_field_label_is_Ukrainian(bool dispatch)
    {
        var html = dispatch
            ? await RenderDeliveriesAsync(UserRole.Dispatcher)
            : await RenderMyDeliveriesAsync();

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

    [Theory]
    [InlineData("DeliveriesPage.razor", "Dispatcher,Admin")]
    [InlineData("MyDeliveriesPage.razor", "Driver,Client")]
    public void Each_screen_is_reserved_to_the_roles_that_have_a_use_for_it(string fileName, string roles)
    {
        // The attribute is a convenience, not the decision (IAccessGuard is), but nothing else pins it.
        var page = SharedMarkup.ReadComponent("Pages", fileName);

        Assert.Contains(
            $"@attribute [Authorize(Roles = \"{roles}\")]",
            page,
            StringComparison.Ordinal);
    }

    private static Task<string> RenderDeliveriesAsync(
        UserRole role,
        IReadOnlyList<DeliverySummary>? board = null,
        StubDeliveryService? service = null) =>
        ComponentRenderer.RenderAsync<Web.Components.Pages.Deliveries.DeliveriesPage>(
            parameters: null,
            services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller(role));
                services.AddSingleton<IDeliveryService>(service ?? new StubDeliveryService(board: board));
                services.AddSingleton<IDriverService>(new StubDriverService());
                services.AddSingleton<IVehicleService>(new StubVehicleService());
                services.AddSingleton<IClientAdministrationService>(new StubClientRoster());
            });

    internal static Task<string> RenderBoardAsync() => RenderDeliveriesAsync(UserRole.Dispatcher);

    // The create page, or with an id the edit page of the stub's first row.
    private static Task<string> RenderFormAsync(int? id = null) =>
        ComponentRenderer.RenderAsync<DeliveryFormPage>(
            id is { } value ? new Dictionary<string, object?> { ["Id"] = value } : null,
            services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller(UserRole.Dispatcher));
                services.AddSingleton<IDeliveryService>(new StubDeliveryService());
                services.AddSingleton<IDriverService>(new StubDriverService());
                services.AddSingleton<IVehicleService>(new StubVehicleService());
                services.AddSingleton<IClientAdministrationService>(new StubClientRoster());
            });

    // The details page of the stub's first row: pending, so no proof service is needed.
    private static Task<string> RenderDetailsAsync(UserRole role) =>
        ComponentRenderer.RenderAsync<DeliveryDetailsPage>(
            new Dictionary<string, object?> { ["Id"] = 1 },
            services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller(role));
                services.AddSingleton<IDeliveryService>(new StubDeliveryService());
                services.AddSingleton<IDriverService>(new StubDriverService());
                services.AddSingleton<IVehicleService>(new StubVehicleService());
                services.AddSingleton<IClientAdministrationService>(new StubClientRoster());
                services.AddSingleton<Application.Deliveries.Proof.IProofOfDeliveryService>(
                    new DeliveryDetailsScreenTests.StubProofService(DeliveryDetailsScreenTests.ProofAnswer.Missing));
            });

    internal static Task<string> RenderOwnDeliveriesAsync() =>
        RenderMyDeliveriesAsync(StubDeliveryService.Assigned);

    private static Task<string> RenderMyDeliveriesAsync(
        IReadOnlyList<AssignedDeliverySummary>? rows = null,
        UserRole role = UserRole.Driver,
        StubDeliveryService? service = null) =>
        ComponentRenderer.RenderAsync<Web.Components.Pages.Deliveries.MyDeliveriesPage>(
            parameters: null,
            services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller(role));
                services.AddSingleton<IDeliveryService>(service ?? new StubDeliveryService(rows ?? []));
            });

    private static DateTimeOffset Local(int year, int month, int day) =>
        new DateTimeOffset(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Local)).ToUniversalTime();

    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk-UA");

    /// <summary>
    /// Composed rather than a literal, so the case passes in any time zone and any year. Its own
    /// shape is pinned by <see cref="CellTextTests"/>; no-break spaces fold as <see cref="Words"/> folds them.
    /// </summary>
    private static string Moment(DateTimeOffset instant)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = Ukrainian;

        try
        {
            return CellText.Moment(instant.ToLocalTime(), TimeProvider.System).Replace('\u00A0', ' ');
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static string Time(DateTimeOffset instant) =>
        instant.ToLocalTime().ToString("t", Ukrainian);

    // Decoded: the window's no-break spaces reach the markup as &#xA0;.
    private static string Words(string html) => Regex
        .Replace(WebUtility.HtmlDecode(SharedMarkup.TextOf(html)), @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(5))
        .Trim();

    private static DeliverySummary Row(
        int id = 1,
        bool assigned = true,
        string details = "Одна палета",
        string? notes = "Подзвонити",
        DeliveryStatus status = DeliveryStatus.Pending,
        DateTimeOffset? created = null,
        bool overdue = false,
        DateTimeOffset? windowEarliest = null,
        DateTimeOffset? windowLatest = null) =>
        new(
            id,
            assigned ? new DeliveryParty(1, "Тарас Шевченко") : null,
            new DeliveryParty(2, "Олена Петренко"),
            new LocationView(new MapLocation(50.4501, 30.5234), null),
            new LocationView(new MapLocation(49.8397, 24.0297), "Львів, площа Ринок"),
            details,
            12.5m,
            notes,
            windowEarliest,
            windowLatest,
            status,
            created ?? Noon,
            overdue);

    private static AssignedDeliverySummary OwnRow(
        int id = 1,
        string details = "Одна палета",
        string? notes = null,
        DeliveryStatus status = DeliveryStatus.Pending,
        DateTimeOffset? windowEarliest = null,
        DateTimeOffset? windowLatest = null) =>
        new(
            id,
            new LocationView(new MapLocation(50.4501, 30.5234), null),
            new LocationView(new MapLocation(49.8397, 24.0297), "Львів, площа Ринок"),
            details,
            12.5m,
            notes,
            windowEarliest,
            windowLatest,
            status,
            Noon,
            false);

    internal sealed class StubCaller(UserRole role) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(1);

        public UserRole Role => role;

        public DriverId? DriverId => role == UserRole.Driver ? new DriverId(1) : null;

        public ClientId? ClientId => role == UserRole.Client ? new ClientId(2) : null;
    }

    /// <summary>Writes answer rather than record: static rendering dispatches no events.</summary>
    internal sealed class StubDeliveryService(
        IReadOnlyList<AssignedDeliverySummary>? assigned = null,
        IReadOnlyList<DeliverySummary>? board = null)
        : IDeliveryService
    {
        internal static readonly AssignedDeliverySummary[] Assigned =
        [
            new(
                1,
                new LocationView(new MapLocation(50.4501, 30.5234), null),
                new LocationView(new MapLocation(49.8397, 24.0297), "Львів, площа Ринок"),
                "Одна палета",
                12.5m,
                null,
                null,
                Noon,
                DeliveryStatus.InTransit,
                Noon,
                true),
        ];

        private static readonly DeliverySummary[] Board =
        [
            new(
                1,
                new DeliveryParty(1, "Тарас Шевченко"),
                new DeliveryParty(2, "Олена Петренко"),
                new LocationView(new MapLocation(50.4501, 30.5234), null),
                new LocationView(new MapLocation(49.8397, 24.0297), "Львів, площа Ринок"),
                "Одна палета",
                12.5m,
                "Подзвонити",
                null,
                Noon,
                DeliveryStatus.Pending,
                Noon,
                true),
            new(
                2,
                null,
                null,
                new LocationView(new MapLocation(50.4501, 30.5234), null),
                new LocationView(new MapLocation(49.8397, 24.0297), null),
                "Дві коробки",
                4m,
                null,
                null,
                null,
                DeliveryStatus.Delivered,
                Noon,
                false),
        ];

        public List<ListDeliveriesQuery> AskedBoard { get; } = [];

        public List<ListDeliveriesQuery> AskedMine { get; } = [];

        public Task<Paged<DeliverySummary>> ListAsync(
            ListDeliveriesQuery query,
            CancellationToken cancellationToken)
        {
            AskedBoard.Add(query);

            return Task.FromResult(TestPage.Of(board ?? Board, query.Offset, query.Limit));
        }

        public Task<Paged<AssignedDeliverySummary>> ListMineAsync(
            ListDeliveriesQuery query,
            CancellationToken cancellationToken)
        {
            AskedMine.Add(query);

            return Task.FromResult(TestPage.Of(assigned ?? [], query.Offset, query.Limit));
        }

        public Task<IReadOnlyList<AssignedDeliverySummary>> ListAllMineAsync(CancellationToken cancellationToken) =>
            Task.FromResult(assigned ?? []);

        public Task<DeliverySummary> GetAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult(Board[0]);

        public Task<AssignedDeliverySummary> GetMineAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch board never reads one delivery as its own.");

        public Task<IReadOnlyList<DeliverySummary>> ListByIdsAsync(
            IReadOnlyCollection<int> ids,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch board reads a page, not a set of ids.");

        public Task<DeliverySummary> CreateAsync(
            CreateDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("Create has its own page.");

        public Task<AssignedDeliverySummary> RequestAsync(
            RequestDeliveryCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Assigned[0]);

        public Task<DeliverySummary> UpdateAsync(
            int id,
            UpdateDeliveryCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Board[0]);

        public Task DeleteAsync(int id, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<TimelineEntryView> ChangeStatusAsync(
            int id,
            ChangeDeliveryStatusCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Entry);

        public Task<TimelineEntryView> AddNoteAsync(
            int id,
            AddDeliveryNoteCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Entry);

        public Task<IReadOnlyList<TimelineEntryView>> ListTimelineAsync(
            int id,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TimelineEntryView>>([Entry]);

        public Task<IReadOnlyList<PlaceMatch>> SearchPlacesAsync(
            SearchPlacesQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PlaceMatch>>([]);

        private static TimelineEntryView Entry => new(
            1,
            "Тарас Шевченко",
            UserRole.Dispatcher,
            DeliveryStatus.Pending,
            DeliveryStatus.InTransit,
            null,
            Noon);
    }

    /// <summary>One rated and one unrated driver, so both branches of the picker's rating render.</summary>
    internal sealed class StubDriverService : IDriverService
    {
        internal static readonly DriverSummary Rated = new(
            new DriverId(1),
            new UserId(10),
            "Тарас",
            "Шевченко",
            "taras@drivetrack.test",
            "ВІ123456",
            5,
            "Рено Мастер",
            "АА1234ВВ",
            Rating: 4.5,
            ReviewCount: 2,
            OnDuty: true);

        internal static readonly DriverSummary Unrated = new(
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

            // Off duty and still offered: the screen flags, never blocks.
            OnDuty: false);

        private static readonly DriverSummary Driver = Rated;

        public Task<Paged<DriverSummary>> ListAsync(
            ListDriversQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<DriverSummary>([Rated, Unrated], query.Offset, query.Limit));

        public Task<IReadOnlyList<DriverSummary>> ListAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DriverSummary>>([Rated, Unrated]);

        public Task<DriverSummary> GetAsync(DriverId id, CancellationToken cancellationToken) =>
            Task.FromResult(Driver);

        public Task<DriverSummary> CreateAsync(
            CreateDriverCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Driver);

        public Task<DriverSummary> UpdateAsync(
            DriverId id,
            UpdateDriverCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Driver);

        public Task DeleteAsync(DriverId id, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    internal sealed class StubVehicleService : IVehicleService
    {
        private static readonly VehicleSummary Held =
            new(5, "Рено Мастер", "АА1234ВВ", 1200m, 42_000, new DateOnly(2026, 12, 1));

        public Task<Paged<VehicleSummary>> ListAsync(
            ListVehiclesQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<VehicleSummary>([Held], query.Offset, query.Limit));

        public Task<IReadOnlyList<VehicleSummary>> ListAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VehicleSummary>>([Held]);

        public Task<IReadOnlyList<VehicleSummary>> ListUnassignedAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VehicleSummary>>([]);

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

    internal sealed class StubClientRoster : IClientAdministrationService
    {
        private static readonly ClientAccount Client = new(
            new UserId(11),
            new ClientId(2),
            "Олена",
            "Петренко",
            "olena@drivetrack.test",
            "+380441234567");

        public Task<Paged<ClientAccount>> ListAsync(
            ListClientsQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<ClientAccount>([Client], query.Offset, query.Limit));

        public Task<IReadOnlyList<ClientAccount>> ListAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClientAccount>>([Client]);

        public Task<ClientAccount> GetAsync(UserId userId, CancellationToken cancellationToken) =>
            Task.FromResult(Client);

        public Task<ClientAccount> UpdateAsync(
            UserId userId,
            UpdateClientCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(Client);

        public Task DeleteAsync(UserId userId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    internal sealed class ProbeBoard : Web.Components.Pages.Deliveries.DeliveriesPage
    {
        public static ProbeBoard? Last { get; private set; }

        public Task SortAsync(DeliverySort column) => SortByAsync(column);

        protected override void OnInitialized()
        {
            base.OnInitialized();

            Last = this;
        }
    }
}
