namespace DriveTrack.Application.Accounts.Dispatchers;

public sealed record CreateDispatcherCommand(
    string? FirstName,
    string? LastName,
    string? Email,
    string? Password);
