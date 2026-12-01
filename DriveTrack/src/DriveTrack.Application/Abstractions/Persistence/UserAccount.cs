using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Common;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Abstractions.Persistence;

/// <summary>Identity stays behind this record: Application never sees <c>ApplicationUser</c>.</summary>
public sealed record UserAccount(
    UserId Id,
    string FirstName,
    string LastName,
    string Email,
    UserRole Role,
    DriverId? DriverId,
    ClientId? ClientId)
{
    public string DisplayName => PersonNames.Display(FirstName, LastName);
}
