
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Web.Components.Pages.Chat;

// Ids are plain ints: Blazor JS interop takes no custom converters, so a typed id would not round-trip.
public sealed record ChatMessageView(
    int Id,
    int? SenderUserId,
    string SenderName,
    DateTimeOffset SentAt,
    string Text);

public sealed record ChatThreadView(
    int DriverId,
    string DriverName,
    IReadOnlyList<ChatMessageView> Messages);

public sealed record ChatThreadSummaryView(
    int DriverId,
    string DriverName,
    string? VehicleModel,
    string? VehicleLicensePlate,
    bool OnDuty);

// Display decisions only; IAccessGuard.RequireChatParticipant in the service is the authorization.
internal static class ChatViews
{
    internal const string LineClassName = "dt-bubble";

    internal const string OwnLineClassName = "dt-bubble--own";

    internal const string OtherLineClassName = "dt-bubble--other";

    internal const string OpenThreadMarkValue = "true";

    internal static bool IsParticipant(UserRole role) =>
        role is UserRole.Dispatcher or UserRole.Driver;

    internal static bool ShowsRoster(UserRole role) => role == UserRole.Dispatcher;

    internal static bool NamesTheDispatchDesk(UserRole role) => role == UserRole.Driver;

    internal static bool NamesTheSelectedDriver(UserRole role, bool hasThread) =>
        role == UserRole.Dispatcher && hasThread;

    // Not the complement of NamesTheSelectedDriver: a driver with no thread yet has nothing to pick.
    internal static bool AsksForAThread(UserRole role, bool hasThread) =>
        role == UserRole.Dispatcher && !hasThread;

    // Null renders no attribute; aria-current="false" on every other row would be announced.
    internal static string? OpenThreadMark(int driverId, int? openDriverId) =>
        driverId == openDriverId ? OpenThreadMarkValue : null;

    // Local means the server's zone: on Blazor Server, ToLocalTime uses the host's time zone, not the browser's.
    internal static bool StartsADay(DateTimeOffset? previous, DateTimeOffset current) =>
        previous is not { } before || DayOf(before) != DayOf(current);

    internal static bool NamesTheDayAsToday(DateTimeOffset sentAt, DateTimeOffset now) =>
        DayOf(sentAt) == DayOf(now);

    // The previous calendar day, not the last 24 hours.
    internal static bool NamesTheDayAsYesterday(DateTimeOffset sentAt, DateTimeOffset now) =>
        DayOf(sentAt) == DayOf(now).AddDays(-1);

    // Not the complement of the two above: a line dated in the future (clock skew) still needs a label.
    internal static bool NamesTheDayByDate(DateTimeOffset sentAt, DateTimeOffset now) =>
        !NamesTheDayAsToday(sentAt, now) && !NamesTheDayAsYesterday(sentAt, now);

    internal static string LineClass(int? senderUserId, int viewerUserId) =>
        senderUserId == viewerUserId
            ? LineClassName + " " + OwnLineClassName
            : LineClassName + " " + OtherLineClassName;

    // Shared by the grouping and the three labels so they agree on where a day starts.
    private static DateOnly DayOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(instant.ToLocalTime().Date);
}
