
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Application.Accounts.Profile;

public sealed record UserProfile(
    UserId UserId,
    string FirstName,
    string LastName,
    string Email,
    UserRole Role,
    string? LicenseNumber,
    string? PhoneNumber);
