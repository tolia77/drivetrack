using System.Globalization;

namespace DriveTrack.Web.Components.Shared.Display;

internal static class CellText
{
    internal const string NoValue = "—";

    // No-break space before the dash, ordinary space after: a narrow cell wraps only at the
    // separator, so the window stacks as "start –" over "end" instead of splitting a moment.
    private const string WindowSeparator = "\u00A0– ";

    private const char NoBreakSpace = '\u00A0';

    // Same local day: the date once, then both times. Crossing midnight: the date on both sides.
    // A single bound is the figure alone; the cell's markup adds the word saying which end it is.
    // Local is the server's zone: the shell renders interactively on the server.
    internal static string Window(DateTimeOffset? earliest, DateTimeOffset? latest, TimeProvider clock)
    {
        var from = earliest?.ToLocalTime();
        var to = latest?.ToLocalTime();

        if (from is { } start && to is { } end)
        {
            if (start.Date == end.Date)
            {
                return Moment(start, clock) + WindowSeparator + Time(end);
            }

            return Moment(start, clock) + WindowSeparator + Moment(end, clock);
        }

        if (from is { } only)
        {
            return Moment(only, clock);
        }

        if (to is { } bound)
        {
            return Moment(bound, clock);
        }

        return NoValue;
    }

    // "Nov 29, 3:38 PM" / "29 лист., 15:38": the month abbreviated, the year only when it is not this
    // one. Spaces inside are no-break, so a moment never splits across lines.
    internal static string Moment(DateTimeOffset instant, TimeProvider clock) =>
        Day(instant, clock) + "," + NoBreakSpace + Time(instant);

    private static string Day(DateTimeOffset instant, TimeProvider clock)
    {
        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        var pattern = instant.Year == clock.GetLocalNow().Year
            ? format.MonthDayPattern.Replace("MMMM", "MMM", StringComparison.Ordinal)
            : format.ShortDatePattern;

        return NoBreak(instant.ToString(pattern, CultureInfo.CurrentCulture));
    }

    private static string Time(DateTimeOffset instant) =>
        NoBreak(instant.ToString("t", CultureInfo.CurrentCulture));

    private static string NoBreak(string text) => text.Replace(' ', NoBreakSpace);
}
