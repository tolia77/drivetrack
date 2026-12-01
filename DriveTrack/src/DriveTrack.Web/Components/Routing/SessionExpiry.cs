using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Web.Components.Routing;

internal static class SessionExpiry
{
    public const string ExpiredNoticeKey = "SessionExpired";

    public const string UnexpectedNoticeKey = "CircuitError";

    public static string NoticeKey(Exception? failure) =>
        IsExpired(failure) ? ExpiredNoticeKey : UnexpectedNoticeKey;

    // Walks the cause chain: failures from lifecycle methods reach an ErrorBoundary wrapped.
    public static bool IsExpired(Exception? failure)
    {
        for (var current = failure; current is not null; current = current.InnerException)
        {
            if (current is DriveTrackException { Code: ErrorCode.AUTH_UNAUTHENTICATED })
            {
                return true;
            }
        }

        return false;
    }
}
