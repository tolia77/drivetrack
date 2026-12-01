namespace DriveTrack.Application.Accounts.Authentication;

public sealed record SignInCommand(string? Email, string? Password);
