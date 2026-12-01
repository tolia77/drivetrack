using System.Globalization;
using DriveTrack.Web.Components.Shared.Display;

namespace DriveTrack.Integration.Tests.Components;

// The screen tests compose their expectations through CellText, so the shape itself is pinned here.
public sealed class CellTextTests
{
    private const char NoBreak = '\u00A0';

    private static readonly int ThisYear = TimeProvider.System.GetLocalNow().Year;

    [Theory]
    [InlineData("uk-UA", "17 вер., 09:00")]
    [InlineData("en-US", "Sep 17, 9:00\u202FAM")]
    public void A_moment_this_year_is_the_short_month_day_and_time(string culture, string expected)
    {
        var text = InCulture(culture, () => CellText.Moment(At(ThisYear, 17, 9), TimeProvider.System));

        Assert.Equal(expected, Folded(text));
    }

    [Fact]
    public void A_moment_in_another_year_carries_the_year()
    {
        var text = InCulture("uk-UA", () => CellText.Moment(At(ThisYear - 1, 17, 9), TimeProvider.System));

        Assert.Equal($"17.09.{ThisYear - 1}, 09:00", Folded(text));
    }

    [Fact]
    public void A_same_day_window_names_the_day_once()
    {
        var text = InCulture("uk-UA", () => CellText.Window(At(ThisYear, 17, 9), At(ThisYear, 17, 12), TimeProvider.System));

        Assert.Equal("17 вер., 09:00 – 12:00", Folded(text));
    }

    [Fact]
    public void A_window_over_midnight_names_both_days()
    {
        var text = InCulture("uk-UA", () => CellText.Window(At(ThisYear, 17, 12), At(ThisYear, 18, 11), TimeProvider.System));

        Assert.Equal("17 вер., 12:00 – 18 вер., 11:00", Folded(text));
    }

    [Fact]
    public void A_window_breaks_only_after_its_dash()
    {
        // Every space is no-break but the one after the dash, so a narrow cell stacks start over end.
        var text = InCulture("uk-UA", () => CellText.Window(At(ThisYear, 17, 12), At(ThisYear, 18, 11), TimeProvider.System));

        Assert.Equal(1, text.Count(character => character == ' '));
        Assert.Contains(NoBreak + "– ", text, StringComparison.Ordinal);
    }

    private static DateTimeOffset At(int year, int day, int hour) =>
        new(new DateTime(year, 9, day, hour, 0, 0, DateTimeKind.Local));

    private static string Folded(string text) => text.Replace(NoBreak, ' ');

    private static string InCulture(string name, Func<string> render)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);

        try
        {
            return render();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
