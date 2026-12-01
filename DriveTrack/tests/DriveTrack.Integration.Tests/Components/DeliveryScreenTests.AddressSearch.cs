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
    // Static rendering dispatches no events, so these drive the form's search state directly.

    [Fact]
    public async Task Each_box_searches_its_own_query()
    {
        var form = new DeliveryForm();
        var asked = new List<string?>();

        form.PickupSearch.Query = "Хрещатик";
        form.DropoffSearch.Query = "Площа Ринок";

        await form.DropoffSearch.RunAsync(Recording(asked, []), TestContext.Current.CancellationToken);

        Assert.Equal(new string?[] { "Площа Ринок" }, asked);

        await form.PickupSearch.RunAsync(Recording(asked, []), TestContext.Current.CancellationToken);

        Assert.Equal(new string?[] { "Площа Ринок", "Хрещатик" }, asked);
    }

    [Fact]
    public async Task Choosing_a_match_sets_that_box_s_point_and_leaves_the_other_alone()
    {
        var form = new DeliveryForm();
        var match = new PlaceMatch("Львів, площа Ринок, 1", new MapLocation(49.8419, 24.0315));

        await form.DropoffSearch.RunAsync(Answering([match]), TestContext.Current.CancellationToken);

        Assert.Single(form.DropoffSearch.Matches);
        Assert.Empty(form.PickupSearch.Matches);

        form.DropoffSearch.Choose(match);

        Assert.Equal(match.Point, form.Dropoff);
        Assert.Null(form.Pickup);

        Assert.Empty(form.DropoffSearch.Matches);
        Assert.False(form.DropoffSearch.FoundNothing);
    }

    [Fact]
    public async Task A_search_that_matched_nothing_says_so_and_an_untouched_box_says_nothing()
    {
        var form = new DeliveryForm();

        Assert.False(form.PickupSearch.FoundNothing);

        await form.PickupSearch.RunAsync(Answering([]), TestContext.Current.CancellationToken);

        Assert.True(form.PickupSearch.FoundNothing);
        Assert.False(form.DropoffSearch.FoundNothing);
    }

    [Fact]
    public async Task A_refused_search_answers_the_failure_keys_and_leaves_the_box_usable()
    {
        var form = new DeliveryForm();

        await form.PickupSearch.RunAsync(
            (_, _) => throw new ValidationException(
                ErrorCode.COMMON_VALIDATION_FAILED,
                "Too short.",
                []),
            TestContext.Current.CancellationToken);

        Assert.NotEmpty(form.PickupSearch.Failures);
        Assert.False(form.PickupSearch.IsBusy);
        Assert.Empty(form.PickupSearch.Matches);

        Assert.False(form.PickupSearch.FoundNothing);
    }

    [Fact]
    public async Task A_box_is_busy_only_while_its_own_lookup_is_running()
    {
        var form = new DeliveryForm();
        var observed = new List<(bool Pickup, bool Dropoff)>();

        await form.PickupSearch.RunAsync(
            (_, _) =>
            {
                observed.Add((form.PickupSearch.IsBusy, form.DropoffSearch.IsBusy));

                return Task.FromResult<IReadOnlyList<PlaceMatch>>([]);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal([(true, false)], observed);
        Assert.False(form.PickupSearch.IsBusy);
    }

    [Fact]
    public async Task Each_box_on_the_request_form_searches_its_own_query()
    {
        var form = new RequestForm();
        var asked = new List<string?>();

        form.PickupSearch.Query = "Хрещатик";
        form.DropoffSearch.Query = "Площа Ринок";

        await form.DropoffSearch.RunAsync(Recording(asked, []), TestContext.Current.CancellationToken);

        Assert.Equal(new string?[] { "Площа Ринок" }, asked);

        await form.PickupSearch.RunAsync(Recording(asked, []), TestContext.Current.CancellationToken);

        Assert.Equal(new string?[] { "Площа Ринок", "Хрещатик" }, asked);
    }

    [Fact]
    public async Task Choosing_a_match_on_the_request_form_sets_that_box_s_point_and_leaves_the_other_alone()
    {
        var form = new RequestForm();
        var match = new PlaceMatch("Львів, площа Ринок, 1", new MapLocation(49.8419, 24.0315));

        await form.DropoffSearch.RunAsync(Answering([match]), TestContext.Current.CancellationToken);

        Assert.Single(form.DropoffSearch.Matches);
        Assert.Empty(form.PickupSearch.Matches);

        form.DropoffSearch.Choose(match);

        Assert.Equal(match.Point, form.Dropoff);
        Assert.Null(form.Pickup);

        var pickup = new PlaceMatch("Київ, вулиця Хрещатик, 1", new MapLocation(50.4472, 30.5222));

        form.PickupSearch.Choose(pickup);

        Assert.Equal(pickup.Point, form.Pickup);
        Assert.Equal(match.Point, form.Dropoff);
    }

    [Fact]
    public void The_request_form_sends_each_point_as_the_field_it_filled()
    {
        var form = new RequestForm
        {
            Pickup = new MapLocation(50.4472, 30.5222),
            Dropoff = new MapLocation(49.8419, 24.0315),
            PackageDetails = "Одна палета",
            PackageWeightKg = 12.5m,
            DeliveryNotes = "Подзвонити за годину",
        };

        var command = form.ToCommand();

        Assert.Equal(new LocationInput(50.4472, 30.5222), command.Pickup);
        Assert.Equal(new LocationInput(49.8419, 24.0315), command.Dropoff);
        Assert.Equal("Одна палета", command.PackageDetails);
        Assert.Equal(12.5m, command.PackageWeightKg);
        Assert.Equal("Подзвонити за годину", command.DeliveryNotes);
    }

    [Fact]
    public void An_unpicked_point_is_sent_as_nothing_rather_than_as_a_guess()
    {
        var command = new RequestForm().ToCommand();

        Assert.Null(command.Pickup);
        Assert.Null(command.Dropoff);
    }

    private static Func<SearchPlacesQuery, CancellationToken, Task<IReadOnlyList<PlaceMatch>>> Recording(
        List<string?> asked,
        IReadOnlyList<PlaceMatch> matches) =>
        (query, _) =>
        {
            asked.Add(query.Query);

            return Task.FromResult(matches);
        };

    private static Func<SearchPlacesQuery, CancellationToken, Task<IReadOnlyList<PlaceMatch>>> Answering(
        IReadOnlyList<PlaceMatch> matches) =>
        (_, _) => Task.FromResult(matches);
}
