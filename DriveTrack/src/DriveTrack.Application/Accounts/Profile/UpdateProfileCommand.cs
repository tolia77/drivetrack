using DriveTrack.Application.Common;

namespace DriveTrack.Application.Accounts.Profile;

public sealed record UpdateProfileCommand(
    Optional<string?> FirstName,
    Optional<string?> LastName,
    Optional<string?> PhoneNumber);
