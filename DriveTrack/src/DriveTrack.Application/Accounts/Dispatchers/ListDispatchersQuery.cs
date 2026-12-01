namespace DriveTrack.Application.Accounts.Dispatchers;

public sealed record ListDispatchersQuery(
    int Offset,
    int Limit,
    string? Sort = null,
    bool Descending = false);

public enum DispatcherSort
{
    FirstName,

    LastName,

    Email,
}
