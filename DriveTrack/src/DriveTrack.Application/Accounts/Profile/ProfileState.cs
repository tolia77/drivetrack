namespace DriveTrack.Application.Accounts.Profile;

public sealed record ProfileState(
    string? FirstName,
    string? LastName,
    string? PhoneNumber,
    bool IsClient);
