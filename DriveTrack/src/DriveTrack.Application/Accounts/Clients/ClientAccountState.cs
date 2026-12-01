namespace DriveTrack.Application.Accounts.Clients;

/// <param name="Password">Null means unchanged: only a hash is stored, so there is nothing to merge.</param>
public sealed record ClientAccountState(
    string? FirstName,
    string? LastName,
    string? PhoneNumber,
    string? Password,
    string? Email);
