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

        return location.Point.Latitude.ToString(CoordinateFormat, CultureInfo.InvariantCulture)
            + Separator
            + location.Point.Longitude.ToString(CoordinateFormat, CultureInfo.InvariantCulture);
    }
}
