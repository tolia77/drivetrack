using System.Globalization;

namespace DriveTrack.Web.Components.Shared.Screens;

// Ukrainian (genitive after "з") takes the singular after counts ending in 1 except 11:
// "з 21 доставки", "з 11 доставок". English takes it after exactly 1.
internal static class PagerText
{
    public static bool TakesSingular(int count, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        if (string.Equals(culture.TwoLetterISOLanguageName, "uk", StringComparison.Ordinal))
        {
            return count % 10 == 1 && count % 100 != 11;
        }

        return count == 1;
    }
}
