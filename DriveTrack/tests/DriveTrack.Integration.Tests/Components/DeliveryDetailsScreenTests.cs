using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Application.Drivers;
using DriveTrack.Application.Vehicles;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Deliveries;
using DriveTrack.Web.Components.Shared.Display;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace DriveTrack.Integration.Tests.Components;

/// <summary>
/// The read-only details page at /deliveries/{id}, row by row through the spec's I/O matrix. Static rendering:
/// no clicks, so the header actions are driven through a probe subclass where a write has to be seen landing.
/// </summary>
public class DeliveryDetailsScreenTests
{
    private static readonly DateTimeOffset Noon = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private const string LongAddress =
        "Ощадбанк, 28/2, вулиця Михайла Грушевського, Урядовий квартал, Липки, Печерський район, Київ, 01008, Україна";

    private static readonly Regex Card = new(
        @"<div\b[^>]*class=""dt-card (?<name>dt-delivery-[a-z]+-card)""[^>]*>",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public void The_page_is_reserved_to_the_roles_the_board_is_reserved_to()
    {
        // The attribute is a convenience, not the decision (IAccessGuard is), but nothing else pins it.
        var page = SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveryDetailsPage.razor");

        Assert.Contains(@"@page ""/deliveries/{Id:int}""", page, StringComparison.Ordinal);
        Assert.Contains(@"@attribute [Authorize(Roles = ""Dispatcher,Admin"")]", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Opened_from_the_board_it_renders_every_card_of_the_delivery()
    {
        var html = await RenderAsync(Delivery());

        Assert.Contains("<h1", html, StringComparison.Ordinal);
        Assert.Contains("Доставка №7", Words(html), StringComparison.Ordinal);
        Assert.Contains(@"href=""deliveries""", html, StringComparison.Ordinal);

        Assert.Equal(
            [
                "dt-delivery-route-card", "dt-delivery-package-card", "dt-delivery-history-card",
                "dt-delivery-schedule-card", "dt-delivery-people-card", "dt-delivery-proof-card",
            ],
            Card.Matches(html).Select(match => match.Groups["name"].Value).ToArray());

        // One map for the route: both ends handed to the one DtMap; the second is the drop-off.
        // Counted on the page only: the edit dialog after it holds the form's two pickers.
        Assert.Equal(1, SharedMarkup.Occurrences(Page(html), @"class=""dt-map"""));

        foreach (var value in new[]
                 {
                     "Львів, площа Ринок", "50.4501; 30.5234", "Одна палета", "12,5", "Подзвонити",
                     "Тарас Шевченко", "Олена Петренко", "Місце забирання", "Місце доставляння",
                 })
        {
            Assert.Contains(value, html, StringComparison.Ordinal);
        }

        Assert.Contains(Moment(Noon), Words(html), StringComparison.Ordinal);

        // The read-only timeline is drawn in place; the dialog's list is built only once it is opened.
        Assert.Contains("dt-delivery-history", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-timeline-list", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_header_carries_edit_and_the_timeline_and_delete_only_for_an_administrator()
    {
        var dispatcher = await RenderAsync(Delivery(), UserRole.Dispatcher);
        var admin = await RenderAsync(Delivery(), UserRole.Admin);

        foreach (var html in new[] { dispatcher, admin })
        {
            var head = SharedMarkup.ElementWithClass(html, "div", "dt-delivery-details__actions");

            Assert.Contains("dt-delivery-edit", head, StringComparison.Ordinal);
            Assert.Contains("dt-delivery-timeline", head, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("dt-delivery-delete", dispatcher, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-confirm-accept", dispatcher, StringComparison.Ordinal);

        Assert.Contains("dt-delivery-delete", admin, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-accept", admin, StringComparison.Ordinal);

        // Nothing on the page itself is editable: the only form is the edit dialog's.
        var page = dispatcher[..dispatcher.IndexOf("<dialog", StringComparison.Ordinal)];

        Assert.DoesNotContain("<input", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<textarea", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<select", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_id_shows_the_not_found_banner_and_the_way_back_and_nothing_else()
    {
        var service = new StubDeliveryService(null);

        var html = await RenderAsync(service, UserRole.Dispatcher, id: 999999);

        Assert.Contains("Не знайдено. Можливо, цей запис уже видалено.", html, StringComparison.Ordinal);
        Assert.Contains(@"href=""deliveries""", html, StringComparison.Ordinal);
        Assert.Contains("До доставок", html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-card", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-delivery-edit", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<dialog", html, StringComparison.Ordinal);

        Assert.Equal([999999], service.Asked);
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.Failed)]
    public async Task A_delivery_not_yet_delivered_shows_one_muted_line_for_the_proof_and_no_delivered_time(
        DeliveryStatus status)
    {
        var html = await RenderAsync(
            Delivery(status: status),
            entries: [Entry(null, DeliveryStatus.Pending, Noon)]);

        var proof = CardBody(html, "dt-delivery-proof-card");

        Assert.Contains("dt-delivery-no-proof", proof, StringComparison.Ordinal);
        Assert.Contains("Підтвердження з’явиться після вручення доставки.", proof, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-banner", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-delivery-delivered-at", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Вручено", CardBody(html, "dt-delivery-schedule-card"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_delivered_delivery_shows_its_proof_and_the_time_the_timeline_recorded()
    {
        var delivered = Noon.AddHours(2);

        var html = await RenderAsync(
            Delivery(status: DeliveryStatus.Delivered),
            entries:
            [
                Entry(null, DeliveryStatus.Pending, Noon),
                Entry(DeliveryStatus.Pending, DeliveryStatus.InTransit, Noon.AddHours(1)),
                Entry(DeliveryStatus.InTransit, DeliveryStatus.Delivered, delivered),
            ],
            proofs: new StubProofService(ProofAnswer.Exists));

        var proof = CardBody(html, "dt-delivery-proof-card");

        Assert.Contains("dt-proof-facts", proof, StringComparison.Ordinal);
        Assert.Contains("Оксана Гриценко", proof, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-delivery-no-proof", proof, StringComparison.Ordinal);

        var schedule = SharedMarkup.ElementWithClass(html, "dd", "dt-delivery-delivered-at");

        Assert.Equal(Moment(delivered), Words(schedule));
        Assert.Contains("Вручено", CardBody(html, "dt-delivery-schedule-card"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_proof_that_fails_to_load_is_reported_inside_its_card_and_the_page_stands()
    {
        // A refusal other than not-found: the proof may exist, so ProofView is built and reports it.
        var html = await RenderAsync(
            Delivery(status: DeliveryStatus.Delivered),
            entries: [Entry(DeliveryStatus.InTransit, DeliveryStatus.Delivered, Noon)],
            proofs: new StubProofService(ProofAnswer.Refused));

        var proof = CardBody(html, "dt-delivery-proof-card");

        Assert.Contains("dt-banner", proof, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-delivery-no-proof", proof, StringComparison.Ordinal);

        // Only in the card: the page's own banner stays empty.
        Assert.DoesNotContain("dt-banner", Page(html)[..Page(html).IndexOf("dt-delivery-proof-card", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.Contains("dt-delivery-route-card", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_delivered_delivery_with_no_proof_says_so_in_one_muted_line_rather_than_an_error()
    {
        // The service lets a delivery be Delivered on a note instead of a proof; that is not "not found".
        var html = await RenderAsync(
            Delivery(status: DeliveryStatus.Delivered),
            entries: [Entry(DeliveryStatus.InTransit, DeliveryStatus.Delivered, Noon)],
            proofs: new StubProofService(ProofAnswer.Missing));

        var proof = CardBody(html, "dt-delivery-proof-card");

        Assert.Contains("dt-delivery-no-proof", proof, StringComparison.Ordinal);
        Assert.Contains(
            "Підтвердження вручення не зафіксовано; причину вказано в історії доставки.",
            proof,
            StringComparison.Ordinal);

        Assert.DoesNotContain("dt-banner", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Не знайдено.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-proof-facts", html, StringComparison.Ordinal);

        // Still delivered, so the schedule keeps the moment the timeline recorded.
        Assert.Contains("dt-delivery-delivered-at", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_refresh_keeps_the_cards_and_the_open_timeline_and_reports_the_failure()
    {
        var service = new StubDeliveryService(Delivery());

        var html = await ComponentRenderer.RenderThenAsync<ProbeDetails>(
            services => Register(services, service, UserRole.Dispatcher),
            async _ =>
            {
                await ProbeDetails.Last!.OpenTimelineAsync();

                // The write committed, then the re-read is refused.
                service.Current = null;

                await ProbeDetails.Last!.ReloadAsync();
            },
            parameters: new Dictionary<string, object?> { ["Id"] = 7 });

        Assert.Equal([7, 7], service.Asked);

        Assert.Contains("Не знайдено. Можливо, цей запис уже видалено.", html, StringComparison.Ordinal);
        Assert.Contains("dt-delivery-route-card", html, StringComparison.Ordinal);
        Assert.Contains("Одна палета", html, StringComparison.Ordinal);
        Assert.Contains("dt-timeline-list", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_opens_the_form_filled_with_the_delivery()
    {
        var service = new StubDeliveryService(Delivery());

        var html = await ComponentRenderer.RenderThenAsync<ProbeDetails>(
            services => Register(services, service, UserRole.Dispatcher, scripted: true),
            _ => ProbeDetails.Last!.EditAsync(),
            parameters: new Dictionary<string, object?> { ["Id"] = 7 });

        Assert.Matches(@"<input\b[^>]*id=""delivery-details""[^>]*value=""Одна палета""", html);
        Assert.Matches(@"<input\b[^>]*id=""delivery-weight""[^>]*value=""12.5""", html);
        Assert.Matches(@"<textarea\b[^>]*id=""delivery-notes""[^>]*>Подзвонити</textarea>", html);

        Assert.Equal("1", SelectedIn(html, "delivery-driver"));
        Assert.Equal("2", SelectedIn(html, "delivery-client"));
    }

    [Fact]
    public async Task A_saved_edit_makes_the_page_read_again_and_a_refused_one_does_not()
    {
        var saved = new StubDeliveryService(Delivery());
        var refused = new StubDeliveryService(Delivery()) { RefuseUpdate = true };

        foreach (var service in new[] { saved, refused })
        {
            await ComponentRenderer.RenderThenAsync<ProbeDetails>(
                services => Register(services, service, UserRole.Dispatcher, scripted: true),
                async _ =>
                {
                    await ProbeDetails.Last!.EditAsync();
                    await ProbeDetails.Last!.FormDialog!.SaveAsync();
                },
                parameters: new Dictionary<string, object?> { ["Id"] = 7 });
        }

        Assert.Equal([7], saved.Updated);
        Assert.Equal([7, 7], saved.Asked);

        Assert.Empty(refused.Updated);
        Assert.Equal([7], refused.Asked);
    }

    [Fact]
    public async Task Only_the_entry_that_set_the_current_status_is_marked_as_current()
    {
        var html = await RenderAsync(
            Delivery(status: DeliveryStatus.InTransit),
            entries:
            [
                Entry(null, DeliveryStatus.Pending, Noon),
                Entry(DeliveryStatus.Pending, DeliveryStatus.InTransit, Noon.AddHours(1)),
                Entry(null, null, Noon.AddHours(2)),
            ]);

        var marks = Regex.Matches(
                Page(html),
                @"dt-timeline-dot-(?:pending|transit|delivered|failed)\b",
                RegexOptions.None,
                TimeSpan.FromSeconds(5))
            .Select(match => match.Value)
            .ToArray();

        Assert.Equal(["dt-timeline-dot-transit"], marks);
    }

    [Fact]
    public void The_delivered_time_is_the_newest_move_to_delivered_and_only_while_the_delivery_is_delivered()
    {
        var first = Entry(DeliveryStatus.InTransit, DeliveryStatus.Delivered, Noon);
        var note = Entry(null, null, Noon.AddHours(1));
        var again = Entry(DeliveryStatus.Failed, DeliveryStatus.Delivered, Noon.AddHours(2));

        Assert.Equal(
            Noon.AddHours(2),
            DeliveryDetailsPage.DeliveredAt(Delivery(status: DeliveryStatus.Delivered), [first, note, again]));

        Assert.Null(DeliveryDetailsPage.DeliveredAt(Delivery(status: DeliveryStatus.Failed), [first]));
        Assert.Null(DeliveryDetailsPage.DeliveredAt(Delivery(status: DeliveryStatus.Delivered), []));
    }

    [Fact]
    public async Task Missing_parties_and_window_read_as_no_driver_no_customer_and_a_dash()
    {
        var html = await RenderAsync(Delivery(assigned: false, window: false));

        var people = CardBody(html, "dt-delivery-people-card");

        Assert.Contains("Без водія", people, StringComparison.Ordinal);
        Assert.Contains("Без замовника", people, StringComparison.Ordinal);

        Assert.Equal("—", Words(SharedMarkup.ElementWithClass(html, "dd", "dt-delivery-window")));
    }

    [Fact]
    public async Task A_window_with_one_bound_says_which_bound_it_is()
    {
        var html = await RenderAsync(Delivery() with { WindowEarliestAt = Noon, WindowLatestAt = null });

        Assert.Equal(
            "з " + Moment(Noon),
            Words(SharedMarkup.ElementWithClass(html, "dd", "dt-delivery-window")));
    }

    [Fact]
    public async Task A_long_address_is_written_out_in_full_and_left_to_wrap()
    {
        var html = await RenderAsync(Delivery() with
        {
            Pickup = new LocationView(new MapLocation(50.4470, 30.5370), LongAddress),
        });

        var pickup = SharedMarkup.ElementWithClass(html, "span", "dt-delivery-pickup");

        Assert.Equal(LongAddress, Words(pickup));

        var css = SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveryDetailsPage.razor.css");
        var rule = css[css.IndexOf(".dt-stop__address {", StringComparison.Ordinal)..];
        rule = rule[..rule.IndexOf('}', StringComparison.Ordinal)];

        Assert.Contains("overflow-wrap: anywhere;", rule, StringComparison.Ordinal);
        Assert.DoesNotContain("nowrap", rule, StringComparison.Ordinal);
        Assert.DoesNotContain("ellipsis", rule, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_label_on_the_page_is_Ukrainian_by_default()
    {
        var html = await RenderAsync(Delivery(status: DeliveryStatus.Pending));

        var labels = Regex.Matches(
                Page(html),
                @"<(?<tag>h1|h2|dt|a|button)\b[^>]*>(?<body>.*?)</\k<tag>>",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5))
            .Select(match => Words(match.Groups["body"].Value))
            .Where(text => text.Length > 0)
            .ToArray();

        Assert.NotEmpty(labels);
        Assert.All(labels, label => Assert.False(SharedMarkup.HasLatinWord(label), label));
        Assert.All(labels, label => Assert.True(SharedMarkup.IsUkrainian(label), label));
    }

    [Fact]
    public async Task Switched_to_English_every_label_is_English()
    {
        // Latin data, so any Cyrillic left on the page is a label that did not switch.
        var delivery = new DeliverySummary(
            7,
            new DeliveryParty(1, "Taras Shevchenko"),
            new DeliveryParty(2, "Olena Petrenko"),
            new LocationView(new MapLocation(50.4501, 30.5234), "10 Khreshchatyk St, Kyiv"),
            new LocationView(new MapLocation(49.8397, 24.0297), "Market Square, Lviv"),
            "One pallet",
            12.5m,
            "Call ahead",
            Noon,
            Noon.AddHours(2),
            DeliveryStatus.InTransit,
            Noon,
            IsOverdue: true);

        var html = await RenderAsync(
            new StubDeliveryService(delivery, [Entry(DeliveryStatus.Pending, DeliveryStatus.InTransit, Noon, "Taras")]),
            UserRole.Dispatcher,
            culture: English);

        var page = Words(Page(html));

        Assert.False(SharedMarkup.IsUkrainian(page), page);

        foreach (var label in new[]
                 {
                     "Back to deliveries", "Delivery #7", "Edit", "Timeline", "Route", "Pickup point",
                     "Drop-off point", "Package", "Package details", "Package weight, kg", "Notes",
                     "Delivery timeline", "Schedule", "Window", "Created", "People", "Driver", "Customer",
                     "Proof of delivery", "Proof of delivery appears once the delivery is handed over.",
                     "In transit", "Overdue",
                 })
        {
            Assert.Contains(label, page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_saved_edit_or_status_change_reloads_the_page_in_place()
    {
        // The dialogs report a committed write through the page's LoadAsync; the source pins the wiring,
        // the probe shows a reload landing without a navigation.
        var source = SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveryDetailsPage.razor");

        Assert.Contains(@"<DeliveryFormDialog @ref=""_formDialog"" OnSaved=""LoadAsync"" />", source, StringComparison.Ordinal);
        Assert.Contains(@"OnChanged=""LoadAsync""", source, StringComparison.Ordinal);

        var service = new StubDeliveryService(Delivery());
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries/7");

        var html = await ComponentRenderer.RenderThenAsync<ProbeDetails>(
            services => Register(services, service, UserRole.Dispatcher, navigation: navigation),
            async _ =>
            {
                service.Current = Delivery(status: DeliveryStatus.InTransit) with { PackageDetails = "Три коробки" };

                await ProbeDetails.Last!.ReloadAsync();
            },
            parameters: new Dictionary<string, object?> { ["Id"] = 7 });

        Assert.Equal([7, 7], service.Asked);
        Assert.Empty(navigation.Visited);

        Assert.Contains("Три коробки", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Одна палета", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_confirmed_delete_lands_on_the_board()
    {
        var service = new StubDeliveryService(Delivery());
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries/7");

        await ComponentRenderer.RenderThenAsync<ProbeDetails>(
            services => Register(services, service, UserRole.Admin, navigation: navigation),
            _ => ProbeDetails.Last!.DeleteAsync(),
            parameters: new Dictionary<string, object?> { ["Id"] = 7 });

        Assert.Equal([7], service.Deleted);
        Assert.Equal(["deliveries"], navigation.Visited);
    }

    [Fact]
    public async Task A_refused_delete_stays_on_the_page_and_says_why()
    {
        var service = new StubDeliveryService(Delivery()) { RefuseDelete = true };
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries/7");

        var html = await ComponentRenderer.RenderThenAsync<ProbeDetails>(
            services => Register(services, service, UserRole.Admin, navigation: navigation),
            _ => ProbeDetails.Last!.DeleteAsync(),
            parameters: new Dictionary<string, object?> { ["Id"] = 7 });

        Assert.Empty(navigation.Visited);
        Assert.Contains("dt-banner", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Ада Лавлейс", "АЛ")]
    [InlineData("Тарас Григорович Шевченко", "ТГ")]
    [InlineData("Ольга", "О")]
    [InlineData("ТОВ «Квітка»", "ТК")]
    [InlineData("𝒜da Lovelace", "𝒜L")]
    public void Initials_are_the_first_letters_of_the_first_two_words(string name, string expected)
    {
        Assert.Equal(expected, DeliveryDetailsPage.Initials(new DeliveryParty(1, name)));
    }

    [Fact]
    public void A_missing_party_has_no_initials_to_show()
    {
        Assert.Equal(CellText.NoValue, DeliveryDetailsPage.Initials(null));
    }

    private static Task<string> RenderAsync(
        DeliverySummary delivery,
        UserRole role = UserRole.Dispatcher,
        IReadOnlyList<TimelineEntryView>? entries = null,
        IProofOfDeliveryService? proofs = null) =>
        RenderAsync(new StubDeliveryService(delivery, entries), role, proofs: proofs, id: delivery.Id);

    private static Task<string> RenderAsync(
        StubDeliveryService service,
        UserRole role,
        IProofOfDeliveryService? proofs = null,
        int id = 7,
        CultureInfo? culture = null) =>
        ComponentRenderer.RenderAsync<DeliveryDetailsPage>(
            new Dictionary<string, object?> { ["Id"] = id },
            services => Register(services, service, role, proofs),
            culture);

    private static void Register(
        IServiceCollection services,
        StubDeliveryService service,
        UserRole role,
        IProofOfDeliveryService? proofs = null,
        NavigationManager? navigation = null,
        bool scripted = false)
    {
        services.AddSingleton<ICurrentUser>(new DeliveryScreenTests.StubCaller(role));
        services.AddSingleton<IDeliveryService>(service);
        services.AddSingleton<IDriverService>(new DeliveryScreenTests.StubDriverService());
        services.AddSingleton<IVehicleService>(new DeliveryScreenTests.StubVehicleService());
        services.AddSingleton<IClientAdministrationService>(new DeliveryScreenTests.StubClientRoster());

        // Read only for a Delivered delivery; the default says none was captured.
        services.AddSingleton(proofs ?? new StubProofService(ProofAnswer.Missing));

        if (navigation is not null)
        {
            services.AddSingleton(navigation);
        }

        // Opening a dialog calls into JavaScript, which the default renderer refuses.
        if (scripted)
        {
            services.AddSingleton<IJSRuntime>(new NoOpJSRuntime());
        }
    }

    // The value of the option the renderer marked selected inside the select with this id.
    private static string SelectedIn(string html, string id)
    {
        var select = Regex.Match(
            html,
            $@"<select\b[^>]*id=""{id}""[^>]*>(?<body>.*?)</select>",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));

        Assert.True(select.Success, $"No select carries id=\"{id}\".");

        var option = Regex.Match(
            select.Groups["body"].Value,
            @"<option\b[^>]*value=""(?<value>[^""]*)""[^>]*\bselected\b",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(option.Success, $"No option is selected in #{id}.");

        return option.Groups["value"].Value;
    }

    private static DeliverySummary Delivery(
        DeliveryStatus status = DeliveryStatus.Pending,
        bool assigned = true,
        bool window = true) =>
        new(
            7,
            assigned ? new DeliveryParty(1, "Тарас Шевченко") : null,
            assigned ? new DeliveryParty(2, "Олена Петренко") : null,
            new LocationView(new MapLocation(50.4501, 30.5234), null),
            new LocationView(new MapLocation(49.8397, 24.0297), "Львів, площа Ринок"),
            "Одна палета",
            12.5m,
            "Подзвонити",
            window ? Noon : null,
            window ? Noon.AddHours(2) : null,
            status,
            Noon,
            false);

    private static TimelineEntryView Entry(
        DeliveryStatus? previous,
        DeliveryStatus? next,
        DateTimeOffset at,
        string actor = "Тарас Шевченко") =>
        new(1, actor, UserRole.Driver, previous, next, null, at);

    // The page itself, without the dialogs that follow it.
    private static string Page(string html)
    {
        var dialog = html.IndexOf("<dialog", StringComparison.Ordinal);

        return dialog < 0 ? html : html[..dialog];
    }

    // From the card's opening tag to the next card (or the end of the page): cards never nest.
    private static string CardBody(string html, string card)
    {
        var page = Page(html);
        var start = page.IndexOf(card, StringComparison.Ordinal);

        Assert.True(start >= 0, $"The page renders no {card}.");

        var next = Card.Match(page, start + card.Length);

        return next.Success ? page[start..next.Index] : page[start..];
    }

    // Composed rather than a literal, so the case passes in any time zone and any year.
    private static string Moment(DateTimeOffset instant)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("uk-UA");

        try
        {
            return CellText.Moment(instant.ToLocalTime(), TimeProvider.System).Replace(' ', ' ');
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static string Words(string html) => Regex
        .Replace(WebUtility.HtmlDecode(SharedMarkup.TextOf(html)), @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(5))
        .Trim();

    internal sealed class ProbeDetails : DeliveryDetailsPage
    {
        public static ProbeDetails? Last { get; private set; }

        public Task ReloadAsync() => InvokeAsync(LoadAsync);

        public Task DeleteAsync() => InvokeAsync(ConfirmDeleteAsync);

        public Task EditAsync() => InvokeAsync(OpenEditAsync);

        public Task OpenTimelineAsync() => InvokeAsync(() =>
        {
            OpenTimeline();

            return Task.CompletedTask;
        });

        protected override void OnInitialized()
        {
            base.OnInitialized();

            Last = this;
        }

        // Re-rendered by hand: the probe calls in from outside an event, which would otherwise render nothing.
        public new Task InvokeAsync(Func<Task> work) => base.InvokeAsync(async () =>
        {
            await work();

            StateHasChanged();
        });
    }

    /// <summary>A null delivery answers every read with the not-found refusal, as an unknown id does.</summary>
    private sealed class StubDeliveryService(
        DeliverySummary? delivery,
        IReadOnlyList<TimelineEntryView>? entries = null) : IDeliveryService
    {
        public DeliverySummary? Current { get; set; } = delivery;

        public bool RefuseDelete { get; init; }

        public bool RefuseUpdate { get; init; }

        public List<int> Updated { get; } = [];

        public List<int> Asked { get; } = [];

        public List<int> Deleted { get; } = [];

        public Task<DeliverySummary> GetAsync(int id, CancellationToken cancellationToken)
        {
            Asked.Add(id);

            return Current is { } found
                ? Task.FromResult(found)
                : Task.FromException<DeliverySummary>(NotFound());
        }

        public Task<IReadOnlyList<TimelineEntryView>> ListTimelineAsync(int id, CancellationToken cancellationToken) =>
            Current is null
                ? Task.FromException<IReadOnlyList<TimelineEntryView>>(NotFound())
                : Task.FromResult(entries ?? [Entry(null, DeliveryStatus.Pending, Noon)]);

        public Task DeleteAsync(int id, CancellationToken cancellationToken)
        {
            if (RefuseDelete)
            {
                return Task.FromException(new ForbiddenException(ErrorCode.AUTH_FORBIDDEN, "refused"));
            }

            Deleted.Add(id);

            return Task.CompletedTask;
        }

        public Task<Paged<DeliverySummary>> ListAsync(ListDeliveriesQuery query, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The details page reads one delivery, never a page.");

        public Task<Paged<AssignedDeliverySummary>> ListMineAsync(
            ListDeliveriesQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The details page is the dispatcher's.");

        public Task<IReadOnlyList<AssignedDeliverySummary>> ListAllMineAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The details page is the dispatcher's.");

        public Task<AssignedDeliverySummary> GetMineAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The details page is the dispatcher's.");

        public Task<IReadOnlyList<DeliverySummary>> ListByIdsAsync(
            IReadOnlyCollection<int> ids,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The details page reads one delivery.");

        public Task<DeliverySummary> CreateAsync(CreateDeliveryCommand command, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Create stays on the board.");

        public Task<AssignedDeliverySummary> RequestAsync(
            RequestDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The details page is the dispatcher's.");

        public Task<DeliverySummary> UpdateAsync(
            int id,
            UpdateDeliveryCommand command,
            CancellationToken cancellationToken)
        {
            if (RefuseUpdate)
            {
                return Task.FromException<DeliverySummary>(
                    new ForbiddenException(ErrorCode.AUTH_FORBIDDEN, "refused"));
            }

            Updated.Add(id);

            return Task.FromResult(Current!);
        }

        public Task<TimelineEntryView> ChangeStatusAsync(
            int id,
            ChangeDeliveryStatusCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("Static rendering opens no timeline dialog.");

        public Task<TimelineEntryView> AddNoteAsync(
            int id,
            AddDeliveryNoteCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("Static rendering opens no timeline dialog.");

        public Task<IReadOnlyList<PlaceMatch>> SearchPlacesAsync(
            SearchPlacesQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PlaceMatch>>([]);

        private static NotFoundException NotFound() =>
            new(ErrorCode.COMMON_NOT_FOUND, "No such delivery.");
    }

    internal enum ProofAnswer
    {
        Exists,

        /// <summary>Delivered on a note: the service answers not-found.</summary>
        Missing,

        Refused,
    }

    internal sealed class StubProofService(ProofAnswer answer) : IProofOfDeliveryService
    {
        public Task<ProofOfDeliveryView> GetAsync(int deliveryId, CancellationToken cancellationToken) =>
            answer switch
            {
                ProofAnswer.Missing => Task.FromException<ProofOfDeliveryView>(
                    new NotFoundException(ErrorCode.COMMON_NOT_FOUND, "No proof.")),
                ProofAnswer.Refused => Task.FromException<ProofOfDeliveryView>(
                    new ForbiddenException(ErrorCode.AUTH_FORBIDDEN, "Refused.")),
                _ => Task.FromResult(new ProofOfDeliveryView(
                    deliveryId,
                    "Оксана Гриценко",
                    new LocationView(new MapLocation(49.8397, 24.0297), null),
                    Noon,
                    "Тарас Шевченко",
                    [new ProofAssetView(3, ProofAssetKind.Signature, "image/png")])),
            };

        public Task<ProofOfDeliveryView> CaptureAsync(
            int deliveryId,
            CaptureProofCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatcher never captures a proof.");

        public Task<ProofAssetContent> OpenAssetAsync(int assetId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Static rendering loads no image.");
    }

    /// <summary>Answers every call with nothing: a dialog's module is imported and opened, and nothing happens.</summary>
    internal sealed class NoOpJSRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromResult(typeof(TValue) == typeof(IJSObjectReference) ? (TValue)(object)new NoOpModule() : default!);

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier,
            CancellationToken cancellationToken,
            object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        private sealed class NoOpModule : IJSObjectReference
        {
            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
                ValueTask.FromResult<TValue>(default!);

            public ValueTask<TValue> InvokeAsync<TValue>(
                string identifier,
                CancellationToken cancellationToken,
                object?[]? args) =>
                ValueTask.FromResult<TValue>(default!);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
