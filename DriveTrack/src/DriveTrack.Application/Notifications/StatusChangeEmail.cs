using System.Globalization;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Resources;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Notifications;

internal static class StatusChangeEmail
{
    public static EmailMessage For(
        string recipient,
        Location dropoff,
        DeliveryStatus previous,
        DeliveryStatus next) =>
        new(
            recipient,
            string.Format(CultureInfo.CurrentCulture, EmailText.StatusChangeSubject, EmailText.Label(next)),
            string.Format(
                CultureInfo.CurrentCulture,
                EmailText.StatusChangeBody,
                Place(dropoff),
                EmailText.Label(previous),
                EmailText.Label(next)));

    // Falls back to the coordinates: the notice does not wait for the geocoder.
    private static string Place(Location location) =>
        string.IsNullOrWhiteSpace(location.Address)
            ? string.Format(CultureInfo.InvariantCulture, "{0:F5}, {1:F5}", location.Latitude, location.Longitude)
            : location.Address;
}
