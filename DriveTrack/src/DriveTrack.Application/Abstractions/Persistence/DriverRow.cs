using DriveTrack.Application.Common;
using DriveTrack.Application.Drivers;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Abstractions.Persistence;

public sealed record DriverRow(Driver Driver, string FirstName, string LastName, string Email);
