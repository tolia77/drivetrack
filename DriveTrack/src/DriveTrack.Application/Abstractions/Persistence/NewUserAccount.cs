using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Common;

namespace DriveTrack.Application.Abstractions.Persistence;

public sealed record NewUserAccount(string FirstName, string LastName, string Email);
