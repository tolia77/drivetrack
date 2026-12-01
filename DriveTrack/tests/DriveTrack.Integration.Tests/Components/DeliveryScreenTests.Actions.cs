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
    public async Task The_dispatch_board_renders_its_rows_through_the_shared_table()
    {
        var html = await RenderDeliveriesAsync(UserRole.Dispatcher);

        Assert.Contains("dt-table-scroll", html, StringComparison.Ordinal);
        Assert.Contains("table-striped", html, StringComparison.Ordinal);

        // `FocusOnNavigate Selector="h1"` in Routes.razor needs an <h1>.
        Assert.Contains("<h1", html, StringComparison.Ordinal);

        Assert.Contains("Шевченко", html, StringComparison.Ordinal);
        Assert.Contains("Петренко", html, StringComparison.Ordinal);
        Assert.Contains("Без водія", html, StringComparison.Ordinal);
        Assert.Contains("Без замовника", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_location_with_no_resolved_address_shows_its_coordinates()
    {
        var html = await RenderDeliveriesAsync(UserRole.Dispatcher);

        Assert.Contains("50.4501; 30.5234", html, StringComparison.Ordinal);

        Assert.Contains("Львів, площа Ринок", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_driver_is_offered_no_way_to_open_a_delivery_at_all()
    {
        var dispatch = await RenderDeliveriesAsync(UserRole.Dispatcher);
        var mine = await RenderMyDeliveriesAsync();

        Assert.Contains("btn btn-primary", dispatch, StringComparison.Ordinal);
        Assert.Contains("Створити", dispatch, StringComparison.Ordinal);

        Assert.DoesNotContain("btn btn-primary", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("Створити", mine, StringComparison.Ordinal);

        Assert.DoesNotContain("delivery-form", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-delivery-edit", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-confirm-accept", mine, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-delivery-request", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("request-form", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("Замовити", mine, StringComparison.Ordinal);

        // Pinned count: the only check that notices a new dialog from another role arriving here.
        Assert.Equal(3, SharedMarkup.Occurrences(mine, "<dialog"));
    }

    [Fact]
    public async Task A_client_is_offered_the_request_action_and_the_form_behind_it()
    {
        var mine = await RenderMyDeliveriesAsync(role: UserRole.Client);

        Assert.Contains("dt-delivery-request", mine, StringComparison.Ordinal);
        Assert.Contains("Замовити доставку", mine, StringComparison.Ordinal);

        Assert.Contains("request-form", mine, StringComparison.Ordinal);
        Assert.Contains("dt-request-pickup-search", mine, StringComparison.Ordinal);
        Assert.Contains("dt-request-dropoff-search", mine, StringComparison.Ordinal);
        Assert.Contains("dt-request-submit", mine, StringComparison.Ordinal);

        Assert.DoesNotContain("delivery-driver", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("delivery-client", mine, StringComparison.Ordinal);

        // The dispatch board's window input ids, so a pasted block is caught.
        Assert.DoesNotContain("delivery-window-earliest", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("delivery-window-latest", mine, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-delivery-create", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("Створити", mine, StringComparison.Ordinal);

        Assert.DoesNotContain("delivery-form", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-delivery-edit", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-confirm-accept", mine, StringComparison.Ordinal);

        Assert.Equal(4, SharedMarkup.Occurrences(mine, "<dialog"));
    }

    [Fact]
    public async Task A_location_cell_is_an_action_on_the_own_deliveries_screen_and_a_plain_line_on_the_board()
    {
        // Static rendering cannot click, so this asserts the cell is a button. The board's route is text:
        // the full addresses and the map are on the details page the row leads to.
        var dispatch = await RenderDeliveriesAsync(UserRole.Dispatcher);
        var driver = await RenderMyDeliveriesAsync(StubDeliveryService.Assigned);
        var customer = await RenderMyDeliveriesAsync(StubDeliveryService.Assigned, UserRole.Client);

        Assert.Contains("dt-delivery-pickup", dispatch, StringComparison.Ordinal);
        Assert.Contains("dt-delivery-dropoff", dispatch, StringComparison.Ordinal);
        Assert.DoesNotContain(@"<button type=""button"" class=""btn btn-link btn-sm dt-delivery-pickup", dispatch, StringComparison.Ordinal);
        Assert.DoesNotContain("Розташування на мапі", dispatch, StringComparison.Ordinal);

        Assert.Contains("dt-my-delivery-pickup", driver, StringComparison.Ordinal);
        Assert.Contains("dt-my-delivery-dropoff", driver, StringComparison.Ordinal);

        Assert.Contains("dt-my-delivery-pickup", customer, StringComparison.Ordinal);
        Assert.Contains("dt-my-delivery-dropoff", customer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Client, true)]
    [InlineData(UserRole.Driver, false)]
    [InlineData(UserRole.Dispatcher, false)]
    [InlineData(UserRole.Admin, false)]
    public void Only_a_client_is_offered_the_request_action(UserRole role, bool offered)
    {
        Assert.Equal(offered, Web.Components.Pages.Deliveries.MyDeliveriesPage.OffersRequest(role));
    }

    [Fact]
    public async Task The_timeline_is_offered_where_a_delivery_is_opened_and_nobody_pays_for_the_panel_until_then()
    {
        // The panel is built only once it is opened; one per row would read the timeline per row. The board
        // offers it no longer: its rows lead to the details page, which carries the action.
        var dispatch = await RenderDeliveriesAsync(UserRole.Dispatcher);
        var details = await RenderDetailsAsync(UserRole.Dispatcher);
        var mine = await RenderMyDeliveriesAsync(StubDeliveryService.Assigned);

        Assert.DoesNotContain("dt-delivery-timeline", dispatch, StringComparison.Ordinal);
        Assert.Contains("dt-delivery-timeline", details, StringComparison.Ordinal);
        Assert.Contains("dt-delivery-timeline", mine, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-timeline-list", dispatch, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-timeline-list", details, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-timeline-list", mine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_own_screens_offer_the_proof_and_only_the_driver_is_offered_the_capture()
    {
        // The dispatcher reads the proof on the details page (DeliveryDetailsScreenTests), not from a board row.
        var dispatch = await RenderDeliveriesAsync(UserRole.Dispatcher);
        var driver = await RenderMyDeliveriesAsync(StubDeliveryService.Assigned);
        var customer = await RenderMyDeliveriesAsync(StubDeliveryService.Assigned, UserRole.Client);

        Assert.DoesNotContain("dt-proof-open", dispatch, StringComparison.Ordinal);
        Assert.Contains("dt-proof-open", driver, StringComparison.Ordinal);
        Assert.Contains("dt-proof-open", customer, StringComparison.Ordinal);

        Assert.Contains("dt-proof-capture", driver, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-proof-capture", dispatch, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-proof-capture", customer, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-proof-facts", dispatch, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-proof-facts", driver, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-proof-form", driver, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_client_reaches_the_own_deliveries_screen_and_its_history_action()
    {
        var html = await RenderMyDeliveriesAsync(
            StubDeliveryService.Assigned, UserRole.Client);

        Assert.Contains("dt-delivery-timeline", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Driver, true)]
    [InlineData(UserRole.Client, false)]
    [InlineData(UserRole.Dispatcher, false)]
    [InlineData(UserRole.Admin, false)]
    public void Only_a_driver_is_drawn_the_transition_buttons_on_their_own_deliveries(
        UserRole role,
        bool expected)
    {
        // Asserted on the flag: the panel is built only after a row is chosen, which static rendering
        // cannot trigger.
        Assert.Equal(expected, Web.Components.Pages.Deliveries.MyDeliveriesPage.OffersStatusChange(role));
    }

    [Fact]
    public async Task Only_an_administrator_is_offered_the_deletion_prompt()
    {
        var admin = await RenderDetailsAsync(UserRole.Admin);
        var dispatcher = await RenderDetailsAsync(UserRole.Dispatcher);

        Assert.Contains("dt-delivery-delete", admin, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-accept", admin, StringComparison.Ordinal);

        Assert.Contains(@"aria-modal=""true""", admin, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-delivery-delete", dispatcher, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-confirm-accept", dispatcher, StringComparison.Ordinal);

        Assert.Contains("dt-delivery-edit", dispatcher, StringComparison.Ordinal);
    }
}
