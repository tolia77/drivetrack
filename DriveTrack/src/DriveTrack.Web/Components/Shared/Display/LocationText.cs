using System.Globalization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;

namespace DriveTrack.Web.Components.Shared.Display;

internal static class LocationText
{
    // Not a comma: Ukrainian uses a decimal comma, so "50,4501, 30,5234" would read as four numbers.
    private const string Separator = "; ";

    // About a metre at these latitudes.
    private const string CoordinateFormat = "0.#####";

    internal static string Describe(LocationView location)
    {
        ArgumentNullException.ThrowIfNull(location);

        if (!string.IsNullOrWhiteSpace(location.Address))
        {
            return location.Address;
        }

        return Describe(location.Point);
    }

    // A bare point: what a picker holds before anything names the place.
    internal static string Describe(MapLocation point) =>
        point.Latitude.ToString(CoordinateFormat, CultureInfo.InvariantCulture)
            + Separator
            + point.Longitude.ToString(CoordinateFormat, CultureInfo.InvariantCulture);
}
