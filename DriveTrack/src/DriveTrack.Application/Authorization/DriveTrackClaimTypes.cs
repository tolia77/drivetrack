using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Authorization;

/// <summary>Shared by the cookie and bearer schemes, which must agree exactly.</summary>
public static class DriveTrackClaimTypes
{
    public const string UserId = "drivetrack/user-id";

    public const string Role = "drivetrack/role";

    public const string DriverId = "drivetrack/driver-id";

    public const string ClientId = "drivetrack/client-id";

    public const string Name = "drivetrack/name";

    public const string Email = "drivetrack/email";
}
