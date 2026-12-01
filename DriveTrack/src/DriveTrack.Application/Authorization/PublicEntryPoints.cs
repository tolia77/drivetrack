namespace DriveTrack.Application.Authorization;

/// <summary>
/// Application service methods allowed to skip <see cref="IAccessGuard"/> because anonymous callers
/// use them. GuardCoverageTests checks both directions, so stale entries fail too.
/// </summary>
public static class PublicEntryPoints
{
    public static readonly IReadOnlySet<string> Methods = new HashSet<string>(StringComparer.Ordinal)
    {
        "UserService.RegisterClientAsync",
        "UserService.SignInAsync",
    };
}
