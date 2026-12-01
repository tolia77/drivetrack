using DriveTrack.Application.Common;

namespace DriveTrack.Application.Accounts.Profile;

public sealed record ChangePasswordCommand(
    string? CurrentPassword,
    string? NewPassword,
    string? NewPasswordConfirmation);
