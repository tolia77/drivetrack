using System.Globalization;
using Microsoft.AspNetCore.Localization;

namespace DriveTrack.Integration.Tests.Support;

// Built with CookieRequestCultureProvider's own formatter so a framework change cannot drift past the tests.
internal static class CultureCookie
{
    public const string Name = "drivetrack.culture";

    // Percent-encoded, as Response.Cookies does; raw, the "=" in "c=uk-UA" would end the value.
    public static string Header(string culture) =>
        $"{Name}={Uri.EscapeDataString(Value(culture))}";

    public static string Value(string culture) =>
        CookieRequestCultureProvider.MakeCookieValue(
            new RequestCulture(CultureInfo.GetCultureInfo(culture)));
}
