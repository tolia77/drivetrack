using System.Globalization;
using System.Resources;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Resources;

// ResourceManager rather than IStringLocalizer keeps this library free of ASP.NET.
internal static class EmailText
{
    private static readonly ResourceManager Resources =
        new("DriveTrack.Application.Resources.EmailText", typeof(EmailText).Assembly);

    // {0} = new status label.
    public static string StatusChangeSubject => Value(nameof(StatusChangeSubject));

    // {0} = dropoff address or coordinates, {1} = previous status label, {2} = new status label.
    public static string StatusChangeBody => Value(nameof(StatusChangeBody));

    public static string Label(DeliveryStatus status) => Value("Status" + status);

    // Falls back to the key rather than throwing, so a missing entry never stops a notification
    // attempt from being recorded.
    private static string Value(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
}
