using System.Globalization;
using System.Reflection;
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
using DriveTrack.Domain.Deliveries;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Failures;
using DriveTrack.Web.Components.Pages.Deliveries;
using DriveTrack.Web.Components.Shared.DesignSystem;
using DriveTrack.Web.Components.Shared.Display;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

/// <summary>
/// The create and edit pages at /deliveries/new and /deliveries/{id}/edit, row by row through the spec's
/// I/O matrix. Static rendering dispatches no events, so a save is driven through a probe subclass.
/// </summary>
public class DeliveryFormScreenTests
{
    private static readonly DateTimeOffset Noon = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private static readonly Regex Card = new(
        @"<div\b[^>]*class=""dt-card (?<name>dt-delivery-editor-[a-z]+-card)""[^>]*>",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public void Both_routes_are_one_page_reserved_to_the_roles_the_board_is_reserved_to()
    {
        // The attribute is a convenience, not the decision (IAccessGuard is); ScreenBoundaryTests asks the app.
        var page = SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveryFormPage.razor");

        Assert.Contains(@"@page ""/deliveries/new""", page, StringComparison.Ordinal);
        Assert.Contains(@"@page ""/deliveries/{Id:int}/edit""", page, StringComparison.Ordinal);
        Assert.Contains(@"@attribute [Authorize(Roles = ""Dispatcher,Admin"")]", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_create_page_lays_out_every_card_under_its_heading_with_the_actions_last()
    {
        var html = await RenderAsync(new StubDeliveryService(null));

        Assert.Matches(@"<h1\b[^>]*>.*?Нова доставка.*?</h1>", html);

        Assert.Equal(
            ["dt-delivery-editor-route-card", "dt-delivery-editor-package-card", "dt-delivery-editor-people-card", "dt-delivery-editor-schedule-card"],
            Card.Matches(html).Select(match => match.Groups["name"].Value).ToArray());

        // The pickers sit in the route card, ahead of the form: inside it, Enter in a search box would submit.
        var form = html.IndexOf(@"id=""delivery-form""", StringComparison.Ordinal);

        Assert.True(form > html.IndexOf("dt-pickup-search", StringComparison.Ordinal));
        Assert.True(form > html.IndexOf("dt-dropoff-search", StringComparison.Ordinal));
        Assert.Equal(2, SharedMarkup.Occurrences(html, @"class=""dt-map"""));

        foreach (var id in new[]
                 {
                     "delivery-details", "delivery-weight", "delivery-notes", "delivery-driver", "delivery-client",
                     "delivery-window-earliest", "delivery-window-latest",
                 })
        {
            Assert.Contains($@"id=""{id}""", html, StringComparison.Ordinal);
        }

        Assert.Contains("Вантажопідйомність автомобіля обраного водія", html, StringComparison.Ordinal);
        Assert.Contains("коли водій може прибути", html, StringComparison.Ordinal);

        // The bar comes after everything it acts on: Cancel, then the create action tied to the form.
        var bar = SharedMarkup.ElementWithClass(html, "div", "dt-delivery-editor__actions");

        Assert.True(html.IndexOf(bar, StringComparison.Ordinal) > form);
        Assert.Contains("dt-delivery-cancel", bar, StringComparison.Ordinal);
        Assert.Matches(@"<button\b[^>]*type=""submit""[^>]*form=""delivery-form""[^>]*class=""dt-delivery-save btn btn-primary""", bar);
        Assert.Contains("Створити доставку", Words(bar), StringComparison.Ordinal);

        Assert.DoesNotContain("<dialog", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_and_its_back_link_lead_to_the_board()
    {
        var html = await RenderAsync(new StubDeliveryService(null));

        Assert.Equal(["deliveries", "deliveries"], Hrefs(html, "dt-delivery-back", "dt-delivery-cancel"));
    }

    [Fact]
    public async Task A_created_delivery_lands_on_its_own_details_page()
    {
        var service = new StubDeliveryService(null);
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries/new");

        await ComponentRenderer.RenderThenAsync<ProbeForm>(
            services => Register(services, service, navigation),
            _ => ProbeForm.Last!.SubmitAsync());

        Assert.Equal(1, service.Created);
        Assert.Empty(service.Updated);
        Assert.Equal(["deliveries/42"], navigation.Visited);
    }

    [Fact]
    public async Task The_edit_page_is_filled_from_the_delivery_with_the_window_in_local_time()
    {
        var service = new StubDeliveryService(Delivery());

        var html = await RenderAsync(service, id: 7);

        Assert.Equal([7], service.Asked);

        Assert.Matches(@"<h1\b[^>]*>.*?Редагування доставки №7.*?</h1>", html);

        Assert.Equal("Одна палета", ValueOf(html, "delivery-details"));
        Assert.Equal("12.5", ValueOf(html, "delivery-weight"));
        Assert.Matches(@"<textarea\b[^>]*id=""delivery-notes""[^>]*>Подзвонити</textarea>", html);

        Assert.Equal("1", SelectedIn(html, "delivery-driver"));
        Assert.Equal("2", SelectedIn(html, "delivery-client"));

        // Stored as instants, edited on the wall clock: what the input shows is the local reading.
        Assert.Equal(LocalInput(Noon), ValueOf(html, "delivery-window-earliest"));
        Assert.Equal(LocalInput(Noon.AddHours(2)), ValueOf(html, "delivery-window-latest"));

        // Both ends are already set, so each picker says so in words beneath its map.
        Assert.Contains("Точку вибрано: 50.4501; 30.5234", html, StringComparison.Ordinal);
        Assert.Contains("Точку вибрано: 49.8397; 24.0297", html, StringComparison.Ordinal);

        var bar = SharedMarkup.ElementWithClass(html, "div", "dt-delivery-editor__actions");

        Assert.Matches(@"class=""dt-delivery-save btn btn-secondary""", bar);
        Assert.Contains("Зберегти зміни", Words(bar), StringComparison.Ordinal);
        Assert.DoesNotContain("Створити", Words(bar), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_edit_and_its_back_link_lead_to_the_delivery()
    {
        var html = await RenderAsync(new StubDeliveryService(Delivery()), id: 7);

        Assert.Equal(["deliveries/7", "deliveries/7"], Hrefs(html, "dt-delivery-back", "dt-delivery-cancel"));
    }

    [Fact]
    public async Task A_saved_edit_goes_back_to_the_delivery_s_details_page()
    {
        var service = new StubDeliveryService(Delivery());
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries/7/edit");

        await ComponentRenderer.RenderThenAsync<ProbeForm>(
            services => Register(services, service, navigation),
            _ => ProbeForm.Last!.SubmitAsync(),
            parameters: new Dictionary<string, object?> { ["Id"] = 7 });

        Assert.Equal([7], service.Updated);
        Assert.Equal(0, service.Created);
        Assert.Equal(["deliveries/7"], navigation.Visited);
    }

    [Fact]
    public async Task A_refused_write_stays_on_the_page_with_the_refusal_under_its_field_and_the_values_kept()
    {
        // As the service raises it: a domain rule with no field, which the screen pins to the weight box.
        var service = new StubDeliveryService(Delivery())
        {
            Refusal = new DomainRuleException(ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY, "too heavy"),
        };
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries/7/edit");

        var html = await ComponentRenderer.RenderThenAsync<ProbeForm>(
            services => Register(services, service, navigation),
            _ => ProbeForm.Last!.SubmitAsync(),
            parameters: new Dictionary<string, object?> { ["Id"] = 7 });

        Assert.Empty(navigation.Visited);
        Assert.Empty(service.Updated);

        // Claimed by the weight box, so it shows there and not again in the banner.
        var weight = html.IndexOf(@"id=""delivery-weight""", StringComparison.Ordinal);
        var error = html.IndexOf("dt-field-error", weight, StringComparison.Ordinal);

        Assert.True(weight > 0 && error > weight, "The capacity refusal is not under the weight box.");
        Assert.True(
            error < html.IndexOf(@"id=""delivery-notes""", StringComparison.Ordinal),
            "The capacity refusal is not under the weight box.");
        Assert.DoesNotContain("alert-danger", html, StringComparison.Ordinal);

        Assert.Contains(@"id=""delivery-form""", html, StringComparison.Ordinal);
        Assert.Equal("Одна палета", ValueOf(html, "delivery-details"));
        Assert.Equal("12.5", ValueOf(html, "delivery-weight"));

        // The control is live again for the next attempt.
        Assert.DoesNotMatch(@"<button\b[^>]*dt-delivery-save[^>]*\bdisabled\b", html);
    }

    [Fact]
    public async Task A_refusal_no_field_claims_reaches_the_banner_and_the_form_stays()
    {
        var service = new StubDeliveryService(null)
        {
            Refusal = new ForbiddenException(ErrorCode.AUTH_FORBIDDEN, "refused"),
        };
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries/new");

        var html = await ComponentRenderer.RenderThenAsync<ProbeForm>(
            services => Register(services, service, navigation),
            _ => ProbeForm.Last!.SubmitAsync());

        Assert.Empty(navigation.Visited);
        Assert.Equal(0, service.Created);

        Assert.Equal(1, SharedMarkup.Occurrences(html, "alert alert-danger"));
        Assert.Contains(@"id=""delivery-form""", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_id_shows_the_not_found_banner_and_the_way_back_and_no_form()
    {
        var service = new StubDeliveryService(null);

        var html = await RenderAsync(service, id: 999999);

        Assert.Equal([999999], service.Asked);

        Assert.Contains("Не знайдено. Можливо, цей запис уже видалено.", html, StringComparison.Ordinal);
        Assert.Contains("dt-delivery-back", html, StringComparison.Ordinal);
        Assert.Contains("До доставок", html, StringComparison.Ordinal);

        Assert.DoesNotContain("delivery-form", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-card", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<input", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-delivery-save", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<h1", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_click_while_the_first_save_is_running_writes_nothing()
    {
        var gate = new TaskCompletionSource<DeliverySummary>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new StubDeliveryService(null) { Gate = gate.Task };
        var navigation = new ComponentRenderer.RecordingNavigationManager("deliveries/new");

        await ComponentRenderer.RenderThenAsync<ProbeForm>(
            services => Register(services, service, navigation),
            async _ =>
            {
                var page = ProbeForm.Last!;

                // Called in from the renderer's own thread, as two clicks would be: the first yields at its await.
                var first = page.SaveAsync();
                var second = page.SaveAsync();

                await second;

                Assert.Equal(1, service.Created);

                gate.SetResult(Delivery() with { Id = 42 });

                await first;
            });

        Assert.Equal(1, service.Created);
        Assert.Equal(["deliveries/42"], navigation.Visited);
    }

    [Fact]
    public async Task The_address_matches_lie_over_the_map_instead_of_pushing_it_down()
    {
        var box = new PlaceSearch(_ => { });

        await box.RunAsync(
            (_, _) => Task.FromResult<IReadOnlyList<PlaceMatch>>(
                [new PlaceMatch("Київ, вулиця Хрещатик, 1", new MapLocation(50.4472, 30.5222))]),
            TestContext.Current.CancellationToken);

        var html = await ComponentRenderer.RenderAsync<DtLocationPicker>(
            new Dictionary<string, object?>
            {
                ["Prefix"] = "pickup",
                ["Label"] = "Місце забирання",
                ["Field"] = "Pickup",
                ["Search"] = box,
            },
            services => services.AddSingleton<IDeliveryService>(new StubDeliveryService(null)));

        // The list hangs from the search row's box, ahead of the map in the flow.
        var search = DivWithClass(html, "dt-addr-search");

        Assert.Contains("dt-addr-matches", search, StringComparison.Ordinal);
        Assert.Contains(@"id=""pickup-search""", search, StringComparison.Ordinal);
        Assert.True(
            html.IndexOf("dt-addr-matches", StringComparison.Ordinal) < html.IndexOf(@"class=""dt-map""", StringComparison.Ordinal),
            "The match list is not ahead of the map.");

        // Out of the flow, so opening it moves nothing; the map keeps Leaflet's z-indexes inside itself.
        var picker = SharedMarkup.ReadShared("DtLocationPicker.razor.css");

        Assert.Contains("position: relative;", Rule(picker, ".dt-addr-search"), StringComparison.Ordinal);

        var matches = Rule(picker, ".dt-addr-matches");

        Assert.Contains("position: absolute;", matches, StringComparison.Ordinal);
        Assert.Contains("top: 100%;", matches, StringComparison.Ordinal);
        // One step above the sticky step, so a page's sticky action bar never covers it.
        Assert.Contains("z-index: calc(var(--dt-z-sticky) + 1);", matches, StringComparison.Ordinal);

        Assert.Contains("isolation: isolate;", Rule(SharedMarkup.ReadShared("DtMap.razor.css"), ".dt-map"), StringComparison.Ordinal);

        // Nothing is chosen yet, so the picker does not claim a point.
        Assert.DoesNotContain("dt-pickup-chosen", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Escape_in_the_search_box_closes_the_matches_without_choosing_one()
    {
        var box = await MatchedAsync();
        MapLocation? told = null;

        var html = await RenderPickerThenAsync(
            box,
            point => told = point,
            picker => picker.CallAsync("KeyDown", new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" }));

        Assert.Empty(box.Matches);
        Assert.DoesNotContain("dt-addr-matches", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-pickup-match", html, StringComparison.Ordinal);

        // Closed, not chosen: the point is untouched and the query stays for another try.
        Assert.Null(told);
        Assert.Equal("Хрещатик", box.Query);
    }

    [Fact]
    public async Task A_point_picked_on_the_map_closes_the_matches_it_lay_under()
    {
        var box = await MatchedAsync();
        var picked = new MapLocation(50.45, 30.52);
        MapLocation? told = null;

        var html = await RenderPickerThenAsync(
            box,
            point => told = point,
            picker => picker.CallAsync("Picked", picked));

        Assert.Empty(box.Matches);
        Assert.DoesNotContain("dt-addr-matches", html, StringComparison.Ordinal);
        Assert.Equal(picked, told);
    }

    [Fact]
    public async Task The_chosen_point_line_is_announced()
    {
        var html = await ComponentRenderer.RenderAsync<DtLocationPicker>(
            new Dictionary<string, object?>
            {
                ["Prefix"] = "pickup",
                ["Label"] = "Місце забирання",
                ["Field"] = "Pickup",
                ["Search"] = new PlaceSearch(_ => { }),
                ["Value"] = (MapLocation?)new MapLocation(50.4501, 30.5234),
            },
            services => services.AddSingleton<IDeliveryService>(new StubDeliveryService(null)));

        Assert.Matches(@"<div\b[^>]*class=""form-text dt-pickup-chosen""[^>]*role=""status""[^>]*>Точку вибрано: 50.4501; 30.5234</div>", html);
    }

    [Fact]
    public async Task In_English_every_word_on_the_page_is_English()
    {
        var create = await RenderAsync(new StubDeliveryService(null), culture: English);
        var delivery = Delivery() with { PackageDetails = "One pallet", DeliveryNotes = "Call ahead" };
        var edit = await RenderAsync(new StubDeliveryService(delivery), id: 7, culture: English);

        foreach (var html in new[] { create, edit })
        {
            // The rosters' names are data, not labels, so the options are left out.
            var page = Words(Regex.Replace(html, "<option\\b.*?</option>", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5)));

            Assert.False(SharedMarkup.IsUkrainian(page), page);
        }

        var createWords = Words(create);

        foreach (var label in new[]
                 {
                     "Back to deliveries", "New delivery", "Route", "Package", "People", "Schedule", "Pickup point",
                     "Drop-off point", "Package details", "Package weight, kg", "Notes", "Driver", "Customer",
                     "Arrive no earlier than", "Arrive no later than", "when the driver may arrive", "Cancel", "Create delivery",
                 })
        {
            Assert.Contains(label, createWords, StringComparison.Ordinal);
        }

        var editWords = Words(edit);

        Assert.Contains("Edit delivery #7", editWords, StringComparison.Ordinal);
        Assert.Contains("Point chosen: 50.4501; 30.5234", editWords, StringComparison.Ordinal);
        Assert.Contains("Save changes", Words(SharedMarkup.ElementWithClass(edit, "div", "dt-delivery-editor__actions")), StringComparison.Ordinal);
    }

    // A pickup box that has searched and holds one match, as after a lookup.
    private static async Task<PlaceSearch> MatchedAsync()
    {
        var box = new PlaceSearch(_ => { }) { Query = "Хрещатик" };

        await box.RunAsync(
            (_, _) => Task.FromResult<IReadOnlyList<PlaceMatch>>(
                [new PlaceMatch("Київ, вулиця Хрещатик, 1", new MapLocation(50.4472, 30.5222))]),
            TestContext.Current.CancellationToken);

        Assert.Single(box.Matches);

        return box;
    }

    private static Task<string> RenderPickerThenAsync(
        PlaceSearch box,
        Action<MapLocation> told,
        Func<ProbePicker, Task> act) =>
        ComponentRenderer.RenderThenAsync<ProbePicker>(
            services => services.AddSingleton<IDeliveryService>(new StubDeliveryService(null)),
            _ => act(ProbePicker.Last!),
            parameters: new Dictionary<string, object?>
            {
                ["Prefix"] = "pickup",
                ["Label"] = "Місце забирання",
                ["Field"] = "Pickup",
                ["Search"] = box,
                ["ValueChanged"] = EventCallback.Factory.Create(new object(), told),
            });

    private static Task<string> RenderAsync(
        StubDeliveryService service,
        int? id = null,
        CultureInfo? culture = null) =>
        ComponentRenderer.RenderAsync<DeliveryFormPage>(
            id is { } value ? new Dictionary<string, object?> { ["Id"] = value } : null,
            services => Register(services, service),
            culture);

    private static void Register(
        IServiceCollection services,
        StubDeliveryService service,
        NavigationManager? navigation = null)
    {
        services.AddSingleton<ICurrentUser>(new DeliveryScreenTests.StubCaller(UserRole.Dispatcher));
        services.AddSingleton<IDeliveryService>(service);
        services.AddSingleton<IDriverService>(new DeliveryScreenTests.StubDriverService());
        services.AddSingleton<IVehicleService>(new DeliveryScreenTests.StubVehicleService());
        services.AddSingleton<IClientAdministrationService>(new DeliveryScreenTests.StubClientRoster());

        if (navigation is not null)
        {
            services.AddSingleton(navigation);
        }
    }

    private static DeliverySummary Delivery() =>
        new(
            7,
            new DeliveryParty(1, "Тарас Шевченко"),
            new DeliveryParty(2, "Олена Петренко"),
            new LocationView(new MapLocation(50.4501, 30.5234), null),
            new LocationView(new MapLocation(49.8397, 24.0297), "Львів, площа Ринок"),
            "Одна палета",
            12.5m,
            "Подзвонити",
            Noon,
            Noon.AddHours(2),
            DeliveryStatus.Pending,
            Noon,
            false);

    // As InputDate writes a datetime-local value, from the instant's local reading.
    private static string LocalInput(DateTimeOffset instant) =>
        instant.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    // The value attribute of the input with this id, whatever order the renderer wrote its attributes in.
    private static string ValueOf(string html, string id)
    {
        var input = Regex.Match(
            html,
            $@"<input\b[^>]*\bid=""{id}""[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(input.Success, $"No input carries id=\"{id}\".");

        var value = Regex.Match(input.Value, @"\bvalue=""(?<value>[^""]*)""", RegexOptions.None, TimeSpan.FromSeconds(5));

        Assert.True(value.Success, $"#{id} carries no value.");

        return WebUtility.HtmlDecode(value.Groups["value"].Value);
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

    // The href of the first link carrying each hook, in the order asked.
    private static string[] Hrefs(string html, params string[] hooks) =>
    [
        .. hooks.Select(hook =>
        {
            var link = Regex.Match(
                html,
                $@"<a\b[^>]*class=""[^""]*\b{Regex.Escape(hook)}\b[^""]*""[^>]*>",
                RegexOptions.None,
                TimeSpan.FromSeconds(5));

            Assert.True(link.Success, $"No link carries '{hook}'.");

            return Regex.Match(link.Value, @"\bhref=""(?<href>[^""]*)""", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Groups["href"].Value;
        }),
    ];

    // The whole <div> carrying the class, nested <div>s included, which a lazy regex would cut at the first close.
    private static string DivWithClass(string html, string className)
    {
        var open = Regex.Match(
            html,
            $@"<div\b[^>]*class=""{Regex.Escape(className)}""[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(open.Success, $"No <div> carries '{className}'.");

        var depth = 0;

        foreach (Match tag in Regex.Matches(html[open.Index..], "</?div\\b", RegexOptions.None, TimeSpan.FromSeconds(5)))
        {
            depth += tag.Value.StartsWith("</", StringComparison.Ordinal) ? -1 : 1;

            if (depth == 0)
            {
                return html.Substring(open.Index, tag.Index);
            }
        }

        throw new InvalidOperationException($"The <div> carrying '{className}' is never closed.");
    }

    // From the selector's opening brace to its closing one: these stylesheets nest no blocks in these rules.
    private static string Rule(string css, string selector)
    {
        var start = Regex.Match(
            css,
            "(?m)^" + Regex.Escape(selector) + @"\s*\{",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(start.Success, $"No rule for {selector}.");

        var end = css.IndexOf('}', start.Index);

        return css[start.Index..end];
    }

    private static string Words(string html) => Regex
        .Replace(WebUtility.HtmlDecode(SharedMarkup.TextOf(html)), @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(5))
        .Trim();

    internal sealed class ProbeForm : DeliveryFormPage
    {
        public static ProbeForm? Last { get; private set; }

        // Re-rendered by hand: the probe calls in from outside an event, which would otherwise render nothing.
        public Task SubmitAsync() => InvokeAsync(async () =>
        {
            await SaveAsync();

            StateHasChanged();
        });

        protected override void OnInitialized()
        {
            base.OnInitialized();

            Last = this;
        }
    }

    /// <summary>
    /// Presses the picker's own private handlers, as the browser would through the bound events that
    /// static rendering never dispatches. Found by name, so a renamed handler fails here rather than passing.
    /// </summary>
    internal sealed class ProbePicker : DtLocationPicker
    {
        public static ProbePicker? Last { get; private set; }

        public Task CallAsync(string handler, object argument) => InvokeAsync(async () =>
        {
            var method = typeof(DtLocationPicker).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.True(method is not null, $"DtLocationPicker has no handler named {handler}.");

            await (Task)method.Invoke(this, [argument])!;

            StateHasChanged();
        });

        protected override void OnInitialized()
        {
            base.OnInitialized();

            Last = this;
        }
    }

    /// <summary>A null delivery answers a read with the not-found refusal, as an unknown id does.</summary>
    private sealed class StubDeliveryService(DeliverySummary? delivery) : IDeliveryService
    {
        public List<int> Asked { get; } = [];

        public List<int> Updated { get; } = [];

        public int Created { get; private set; }

        // Raised by either write, as the service refuses a form it will not accept.
        public DriveTrackException? Refusal { get; init; }

        // Holds a create open until the test releases it.
        public Task<DeliverySummary>? Gate { get; init; }

        public Task<DeliverySummary> GetAsync(int id, CancellationToken cancellationToken)
        {
            Asked.Add(id);

            return delivery is { } found
                ? Task.FromResult(found)
                : Task.FromException<DeliverySummary>(new NotFoundException(ErrorCode.COMMON_NOT_FOUND, "No such delivery."));
        }

        public Task<DeliverySummary> CreateAsync(CreateDeliveryCommand command, CancellationToken cancellationToken)
        {
            if (Refusal is not null)
            {
                return Task.FromException<DeliverySummary>(Refusal);
            }

            Created++;

            return Gate ?? Task.FromResult(Delivery() with { Id = 42 });
        }

        public Task<DeliverySummary> UpdateAsync(
            int id,
            UpdateDeliveryCommand command,
            CancellationToken cancellationToken)
        {
            if (Refusal is not null)
            {
                return Task.FromException<DeliverySummary>(Refusal);
            }

            Updated.Add(id);

            return Task.FromResult(delivery!);
        }

        public Task<IReadOnlyList<PlaceMatch>> SearchPlacesAsync(
            SearchPlacesQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PlaceMatch>>([]);

        public Task<Paged<DeliverySummary>> ListAsync(ListDeliveriesQuery query, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The form reads one delivery, never a page.");

        public Task<Paged<AssignedDeliverySummary>> ListMineAsync(
            ListDeliveriesQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The form is the dispatcher's.");

        public Task<IReadOnlyList<AssignedDeliverySummary>> ListAllMineAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The form is the dispatcher's.");

        public Task<AssignedDeliverySummary> GetMineAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The form is the dispatcher's.");

        public Task<IReadOnlyList<DeliverySummary>> ListByIdsAsync(
            IReadOnlyCollection<int> ids,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The form reads one delivery.");

        public Task<AssignedDeliverySummary> RequestAsync(
            RequestDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The form is the dispatcher's.");

        public Task DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Delete is on the details page.");

        public Task<TimelineEntryView> ChangeStatusAsync(
            int id,
            ChangeDeliveryStatusCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The status changes on the details page.");

        public Task<TimelineEntryView> AddNoteAsync(
            int id,
            AddDeliveryNoteCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("Notes are added on the details page.");

        public Task<IReadOnlyList<TimelineEntryView>> ListTimelineAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The form reads no timeline.");
    }
}
