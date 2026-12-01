using System.Text.Json.Serialization;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Accounts.Authentication;

public sealed record AuthenticatedSession(
    UserId UserId,
    string FirstName,
    string LastName,
    string Email,
    UserRole Role,
    string AccessToken,
    DriverId? DriverId,
    ClientId? ClientId)
{
    /// <summary>Compared on cookie revalidation so a password change or account deletion ends the session; server-side only.</summary>
    [JsonIgnore]
    public string? SecurityStamp { get; init; }
}
