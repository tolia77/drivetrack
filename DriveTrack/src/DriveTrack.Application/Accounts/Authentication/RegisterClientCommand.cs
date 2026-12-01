namespace DriveTrack.Application.Accounts.Authentication;

public sealed record RegisterClientCommand(
    string? FirstName,
    string? LastName,
    string? Email,
    string? PhoneNumber,
    string? Password,
    string? PasswordConfirmation);
