
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Application.Accounts.Dispatchers;

public sealed record DispatcherAccount(UserId UserId, string FirstName, string LastName, string Email);
