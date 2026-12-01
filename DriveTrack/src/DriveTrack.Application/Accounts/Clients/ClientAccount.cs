
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;

namespace DriveTrack.Application.Accounts.Clients;

public sealed record ClientAccount(
    UserId UserId,
    ClientId ClientId,
    string FirstName,
    string LastName,
    string Email,
    string PhoneNumber);
