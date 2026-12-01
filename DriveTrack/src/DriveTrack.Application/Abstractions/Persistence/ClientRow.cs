using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Common;
using DriveTrack.Domain.Clients;

namespace DriveTrack.Application.Abstractions.Persistence;

public sealed record ClientRow(Client Client, string FirstName, string LastName, string Email);
