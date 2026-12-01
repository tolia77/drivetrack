using System.Globalization;

namespace DriveTrack.Web.Components.Shared.Display;

internal static class CellText
{
    internal const string NoValue = "—";

    private const string WindowSeparator = " – ";

    // Same local day: the date once, then both times. Crossing midnight: the date on both sides.
    // A single bound is the figure alone; the cell's markup adds the word saying which end it is.
    // Local is the server's zone: the shell renders interactively on the server.
    internal static string Window(DateTimeOffset? earliest, DateTimeOffset? latest)
    {
        var from = earliest?.ToLocalTime();
        var to = latest?.ToLocalTime();

        if (from is { } start && to is { } end)
        {
            if (start.Date == end.Date)
            {
                return Moment(start) + WindowSeparator + end.ToString("t", CultureInfo.CurrentCulture);
            }

            return Moment(start) + WindowSeparator + Moment(end);
        }

        if (from is { } only)
        {
            return Moment(only);
        }

        if (to is { } bound)
        {
            return Moment(bound);
        }

        return NoValue;
    }

    internal static string Moment(DateTimeOffset instant) =>
        instant.ToString("g", CultureInfo.CurrentCulture);
}
