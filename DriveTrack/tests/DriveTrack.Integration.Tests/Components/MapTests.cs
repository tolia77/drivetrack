using System.Text.RegularExpressions;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Shared.DesignSystem;

namespace DriveTrack.Integration.Tests.Components;

public class MapTests
{
    [Fact]
    public async Task The_container_carries_a_generated_id_and_a_localized_label()
    {
        var html = await ComponentRenderer.RenderAsync<DtMap>(new Dictionary<string, object?>
        {
            ["Value"] = new MapLocation(50.4501, 30.5234),
            ["Zoom"] = 14,
        });

        var id = Regex.Match(
            html,
            @"id=""(?<id>dt-map-[0-9a-f]{32})""",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(
            id.Success,
            $"The map container has no generated id, so Leaflet has nothing to attach to:"
                + $"{Environment.NewLine}{html}");

        var label = Regex.Match(
            html,
            @"aria-label=""(?<label>[^""]*)""",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(label.Success, $"The map container carries no aria-label:{Environment.NewLine}{html}");

        var text = label.Groups["label"].Value;

        Assert.True(SharedMarkup.IsUkrainian(text), $"The map label reads '{text}'.");
        Assert.False(SharedMarkup.HasLatinWord(text), $"The map label reads '{text}'.");
    }

    [Fact]
    public void The_coordinates_the_component_is_handed_reach_the_module_unchanged()
    {
        var component = SharedMarkup.ReadShared("DtMap.razor");
        var module = SharedMarkup.ReadShared("DtMap.razor.js");

        Assert.Contains(
            @"""create"", _containerId, _self, latitude, longitude, Zoom, Picker, Point(Second)",
            component,
            StringComparison.Ordinal);

        Assert.Contains(
            "export async function create(containerId, dotNetRef, latitude, longitude, zoom, picker, second = null)",
            module,
            StringComparison.Ordinal);

        Assert.Contains(@"""setView"", _handle, value.Latitude, value.Longitude, Point(Second)", component, StringComparison.Ordinal);
        Assert.Contains("export function setView(handle, latitude, longitude, second = null)", module, StringComparison.Ordinal);
    }

    [Fact]
    public void A_second_point_is_optional_and_a_map_without_one_keeps_its_single_default_marker()
    {
        // The second point defaults to null on both sides, so every existing single-point caller is unchanged.
        var component = SharedMarkup.ReadShared("DtMap.razor");
        var module = SharedMarkup.ReadShared("DtMap.razor.js");

        Assert.Contains("public MapLocation? Second { get; set; }", component, StringComparison.Ordinal);
        Assert.Contains("location is { } point ? new { latitude = point.Latitude, longitude = point.Longitude } : null", component, StringComparison.Ordinal);

        Assert.Contains(": L.marker([latitude, longitude]).addTo(map);", module, StringComparison.Ordinal);
        Assert.Contains("fitBounds(", module, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(90.0001, 0)]
    [InlineData(-90.0001, 0)]
    [InlineData(double.NaN, 0)]
    public void A_latitude_outside_the_decimal_degree_range_is_refused(double latitude, double longitude)
    {
        var failure = Assert.Throws<ArgumentOutOfRangeException>(
            () => new MapLocation(latitude, longitude));

        Assert.Equal("latitude", failure.ParamName);
    }

    [Theory]
    [InlineData(0, 180.0001)]
    [InlineData(0, -180.0001)]
    [InlineData(0, double.NaN)]
    public void A_longitude_outside_the_decimal_degree_range_is_refused(double latitude, double longitude)
    {
        var failure = Assert.Throws<ArgumentOutOfRangeException>(
            () => new MapLocation(latitude, longitude));

        Assert.Equal("longitude", failure.ParamName);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 180)]
    [InlineData(-90, -180)]
    [InlineData(50.4501, 30.5234)]
    public void A_coordinate_on_the_boundary_is_a_place(double latitude, double longitude)
    {
        var location = new MapLocation(latitude, longitude);

        Assert.Equal(latitude, location.Latitude);
        Assert.Equal(longitude, location.Longitude);
    }

    [Fact]
    public void A_click_handler_is_registered_only_while_picking_is_on()
    {
        var module = SharedMarkup.ReadShared("DtMap.razor.js");

        Assert.Equal(1, SharedMarkup.Occurrences(module, @"map.on(""click"""));

        var guard = module.IndexOf("if (picker)", StringComparison.Ordinal);
        var registration = module.IndexOf(@"map.on(""click""", StringComparison.Ordinal);

        Assert.True(guard >= 0, "The module does not branch on the picker flag.");
        Assert.True(registration > guard, "The click handler is registered outside the picker branch.");

        // More braces opened than closed between guard and registration means it is still inside the branch.
        var branch = module[guard..registration];

        Assert.True(
            SharedMarkup.Occurrences(branch, "{") > SharedMarkup.Occurrences(branch, "}"),
            "The picker branch has already closed by the time the click handler is registered.");

        Assert.Contains(@"invokeMethodAsync(""OnPickedAsync""", module, StringComparison.Ordinal);
        Assert.Contains("public Task OnPickedAsync(double latitude, double longitude)",
            SharedMarkup.ReadShared("DtMap.razor"), StringComparison.Ordinal);
    }
}
