namespace DriveTrack.Application.Accounts.Clients;

public sealed record ListClientsQuery(
    int Offset,
    int Limit,
    string? Sort = null,
    bool Descending = false);

public enum ClientSort
{
    FirstName,

    LastName,

    Email,

    PhoneNumber,
}
