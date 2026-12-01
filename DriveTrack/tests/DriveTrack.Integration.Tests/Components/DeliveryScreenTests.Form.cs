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
using DeliveryForm = DriveTrack.Web.Components.Pages.Deliveries.DeliveryFormPage.DeliveryForm;
using RequestForm = DriveTrack.Web.Components.Pages.Deliveries.MyDeliveriesPage.RequestForm;

namespace DriveTrack.Integration.Tests.Components;

public partial class DeliveryScreenTests
{
    [Fact]
    public async Task The_form_page_embeds_two_pickers_and_the_board_draws_no_map()
    {
        // The board hosts no form and no map: create has its own page, the route map is on the details page.
        var board = await RenderDeliveriesAsync(UserRole.Dispatcher);

        Assert.Equal(0, SharedMarkup.Occurrences(board, @"class=""dt-map"""));
        Assert.DoesNotContain(@"id=""delivery-form""", board, StringComparison.Ordinal);

        var form = await RenderFormAsync();

        Assert.Equal(2, SharedMarkup.Occurrences(form, @"class=""dt-map"""));
        Assert.Contains(@"id=""delivery-form""", form, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_form_page_serves_both_create_and_edit_and_no_screen_hosts_a_form_dialog()
    {
        var page = SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveryFormPage.razor");

        Assert.Contains(@"@page ""/deliveries/new""", page, StringComparison.Ordinal);
        Assert.Contains(@"@page ""/deliveries/{Id:int}/edit""", page, StringComparison.Ordinal);

        foreach (var html in new[] { await RenderFormAsync(), await RenderFormAsync(id: 1) })
        {
            Assert.Contains(@"id=""delivery-form""", html, StringComparison.Ordinal);
            Assert.Contains("dt-delivery-save", html, StringComparison.Ordinal);
            Assert.DoesNotContain("<dialog", html, StringComparison.Ordinal);
        }

        foreach (var screen in new[] { "DeliveriesPage.razor", "DeliveryDetailsPage.razor" })
        {
            Assert.DoesNotContain(
                "DeliveryFormDialog",
                SharedMarkup.ReadComponent("Pages", "Deliveries", screen),
                StringComparison.Ordinal);
        }

        Assert.False(
            File.Exists(Path.Combine(SharedMarkup.ComponentsDirectory, "Pages", "Deliveries", "DeliveryFormDialog.razor")),
            "The form dialog is back.");
    }

    [Fact]
    public async Task The_dispatchers_page_and_the_clients_dialog_lay_their_two_pickers_out_the_same_way()
    {
        // Both role screens go through one case: the past regression changed one twin and not the other.
        var page = await RenderFormAsync();
        var form = page.IndexOf(@"id=""delivery-form""", StringComparison.Ordinal);

        Assert.True(form > 0, "No element carries id=\"delivery-form\".");

        // The route card comes before the form: the pickers sit outside it so Enter cannot submit.
        AssertPickersShareOneRow(page[..form]);

        var mine = await RenderMyDeliveriesAsync(role: UserRole.Client);
        var request = mine.IndexOf(@"id=""request-form""", StringComparison.Ordinal);

        Assert.True(request > 0, "No element carries id=\"request-form\".");

        // DtDialog renders flat, never nested, so the nearest preceding <dialog> is the enclosing one.
        var panel = mine[mine.LastIndexOf("<dialog", request, StringComparison.Ordinal)..request];

        Assert.Contains("dt-dialog-wide", panel, StringComparison.Ordinal);
        AssertPickersShareOneRow(panel);
    }

    // Scoped by the caller: page-wide counts can't see the structure.
    private static void AssertPickersShareOneRow(string scope)
    {
        var rows = PickerRow.Matches(scope);

        Assert.True(rows.Count == 1, "The two pickers are not laid out in one row.");

        // Matched as a class token, so a column that gains a second class still counts.
        var columns = Column.Matches(scope).Select(match => match.Index).ToArray();

        Assert.Equal(2, columns.Length);
        Assert.All(columns, column => Assert.True(column > rows[0].Index, "A picker column sits outside the row."));
    }

    [Fact]
    public async Task The_form_shows_the_capacity_the_dispatcher_is_about_to_exceed()
    {
        var html = await RenderFormAsync();

        Assert.Contains("Вантажопідйомність автомобіля обраного водія", html, StringComparison.Ordinal);
        Assert.Contains(@"id=""delivery-weight""", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_driver_picker_names_each_drivers_standing_and_whether_they_are_on_duty()
    {
        // The rating and duty marker are composed in C# inside <option>, so the stub needs one driver of each kind.
        var html = await RenderFormAsync();

        var options = Regex.Matches(
                html,
                @"<option\b[^>]*>(?<body>.*?)</option>",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5))
            .Select(match => System.Net.WebUtility.HtmlDecode(match.Groups["body"].Value).Trim())
            .ToArray();

        // uk-UA uses a decimal comma.
        Assert.Contains("Тарас Шевченко — 4,5 — На зміні", options);

        // An unreviewed driver shows the "no value" text, never zero. An off-duty driver is flagged, not
        // filtered out or disabled.
        Assert.Contains("Олег Коваль — Немає оцінок — Не на зміні", options);

        var offDuty = Regex.Match(
            html,
            @"<option\b[^>]*>[^<]*Олег Коваль[^<]*</option>",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));

        Assert.True(offDuty.Success, "The picker dropped the off-duty driver instead of marking them.");
        Assert.DoesNotContain("disabled", offDuty.Value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_capacity_hint_reads_the_vehicle_the_selected_driver_holds()
    {
        // Static rendering selects no driver, so the hint is always a dash there; the lookup is checked here.
        var drivers = new[]
        {
            new DriverSummary(
                new DriverId(1),
                new UserId(10),
                "Тарас",
                "Шевченко",
                "taras@drivetrack.test",
                "ВІ123456",
                5,
                "Рено Мастер",
                "АА1234ВВ",
                Rating: null,
                ReviewCount: 0,

                OnDuty: true),
            new DriverSummary(
                new DriverId(2),
                new UserId(11),
                "Іван",
                "Коваль",
                "ivan@drivetrack.test",
                "ВІ654321",
                VehicleId: null,
                VehicleModel: null,
                VehicleLicensePlate: null,
                Rating: null,
                ReviewCount: 0,
                OnDuty: false),
        };

        var vehicles = new[]
        {
            new VehicleSummary(5, "Рено Мастер", "АА1234ВВ", 1200m, 42_000, new DateOnly(2026, 12, 1)),
        };

        Assert.Equal(1200m, DeliveryFormPage.CapacityOf(drivers, vehicles, driverId: 1));

        Assert.Null(DeliveryFormPage.CapacityOf(drivers, vehicles, driverId: 2));

        Assert.Null(DeliveryFormPage.CapacityOf(drivers, vehicles, driverId: null));
        Assert.Null(DeliveryFormPage.CapacityOf(drivers, vehicles, driverId: 99));

        // The driver holds a vehicle that fell outside the page of fleet rows the form fetched.
        Assert.Null(DeliveryFormPage.CapacityOf(drivers, [], driverId: 1));
    }

    [Theory]
    [InlineData("DeliveryFormPage.razor", "_form", "")]
    [InlineData("MyDeliveriesPage.razor", "_request", "request-")]
    public void Each_address_box_is_wired_to_the_point_it_is_labelled_with(
        string fileName,
        string model,
        string stem)
    {
        // Read from source: a render can't show which holder each picker was handed, and swapped attributes
        // would cross pickup and dropoff with everything else green.
        var calls = Picker.Matches(SharedMarkup.ReadComponent("Pages", fileName));

        Assert.Equal(2, calls.Count);

        foreach (var point in new[] { "Pickup", "Dropoff" })
        {
            var call = Assert.Single(
                calls,
                match => AttributeOf(match, "Prefix") == stem + point.ToLowerInvariant());

            Assert.Equal(point, AttributeOf(call, "Field"));
            Assert.Equal($"{model}.{point}Search", AttributeOf(call, "Search"));
            Assert.Equal($"{model}.{point}", AttributeOf(call, "Value"));

            Assert.Contains(point, AttributeOf(call, "ValueChanged"), StringComparison.Ordinal);
            Assert.Contains(
                $@"Localizer[""{point}""]",
                call.Groups["attributes"].Value,
                StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("request-dropoff")]
    [InlineData("pickup")]
    public async Task The_picker_writes_its_caller_s_stem_into_every_hook(string prefix)
    {
        // Two stems catch hooks hard-coded to one word; two renders per stem because the found-nothing line
        // and the matches are mutually exclusive.
        var found = new PlaceMatch("Київ, вулиця Хрещатик, 1", new MapLocation(50.4472, 30.5222));

        var empty = await RenderPickerAsync(prefix, Answering([]));
        var matched = await RenderPickerAsync(prefix, Answering([found]));

        Assert.Contains($@"id=""{prefix}-search""", empty, StringComparison.Ordinal);
        Assert.Contains($@"for=""{prefix}-search""", empty, StringComparison.Ordinal);
        Assert.Contains($"dt-{prefix}-search", empty, StringComparison.Ordinal);
        Assert.Contains($"dt-{prefix}-empty", empty, StringComparison.Ordinal);
        Assert.DoesNotContain($"dt-{prefix}-match", empty, StringComparison.Ordinal);

        Assert.Contains($"dt-{prefix}-match", matched, StringComparison.Ordinal);
        Assert.Contains(found.Address, matched, StringComparison.Ordinal);
        Assert.DoesNotContain($"dt-{prefix}-empty", matched, StringComparison.Ordinal);

        foreach (var stray in Stems.Where(stem => stem != prefix))
        {
            foreach (var html in new[] { empty, matched })
            {
                Assert.DoesNotContain($"dt-{stray}-", html, StringComparison.Ordinal);
                Assert.DoesNotContain($@"id=""{stray}-search""", html, StringComparison.Ordinal);
            }
        }

        // The message must sit below the map, not above it beside the search box.
        Assert.Contains(PickerLabel, empty, StringComparison.Ordinal);

        var map = empty.IndexOf(@"class=""dt-map""", StringComparison.Ordinal);
        var message = empty.IndexOf(@"class=""form-text dt-field-error""", StringComparison.Ordinal);

        Assert.True(map >= 0, "The picker renders no map.");
        Assert.True(message > map, "The refusal about the point is not rendered beneath the map.");
    }

    [Theory]
    [InlineData("private Task ChooseAsync(PlaceMatch match)")]
    [InlineData("private Task Picked(MapLocation point)")]
    public void The_picker_tells_its_caller_the_point_moved_however_it_was_picked(string handler)
    {
        // Read from source: a render can't press the handler, and a no-op body would leave everything else green.
        var picker = SharedMarkup.ReadShared("DtLocationPicker.razor");

        Assert.Contains(
            "ValueChanged.InvokeAsync(",
            MemberBody(picker, handler),
            StringComparison.Ordinal);
    }

    // Driven before the render: static rendering dispatches no events.
    private static async Task<string> RenderPickerAsync(
        string prefix,
        Func<SearchPlacesQuery, CancellationToken, Task<IReadOnlyList<PlaceMatch>>> search)
    {
        var box = new PlaceSearch(_ => { });

        await box.RunAsync(search, TestContext.Current.CancellationToken);

        return await ComponentRenderer.RenderAsync<DtLocationPicker>(
            new Dictionary<string, object?>
            {
                ["Prefix"] = prefix,
                ["Label"] = PickerLabel,
                ["Field"] = "Dropoff",
                ["Search"] = box,

                ["Failures"] = (IReadOnlyList<ScreenFailure>)
                [
                    new ScreenFailure("Dropoff", nameof(ErrorCode.COMMON_FIELD_REQUIRED)),
                ],
            },
            services => services.AddSingleton<IDeliveryService>(new StubDeliveryService()));
    }

    // Ends at the next `///` at member indentation: every member in that file carries a doc comment.
    private static string MemberBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);

        Assert.True(start >= 0, $"No member declared as '{signature}'.");

        var body = source[(start + signature.Length)..];
        var next = Regex.Match(body, @"\n    (private|protected|public|internal|\[|\})");

        return next.Success ? body[..next.Index] : body;
    }

    private static string AttributeOf(Match call, string name) =>
        Regex.Match(
            call.Groups["attributes"].Value,
            $@"\b{name}\s*=\s*""(?<value>[^""]*)""",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5))
            .Groups["value"].Value;
}
