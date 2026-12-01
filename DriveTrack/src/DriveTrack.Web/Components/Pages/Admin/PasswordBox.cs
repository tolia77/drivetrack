using DriveTrack.Application.Common;

namespace DriveTrack.Web.Components.Pages.Admin;

internal static class PasswordBox
{
    // Whitespace-only counts as untyped (Absent); otherwise passed through untrimmed, as spaces may be part of the password.
    public static Optional<string?> ToOptional(string? typed) =>
        string.IsNullOrWhiteSpace(typed)
            ? Optional<string?>.Absent
            : Optional<string?>.Present(typed);
}
