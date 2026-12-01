
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Authorization;

/// <summary>
/// Row-scoping predicate for repository queries; both null means unrestricted. It must reach the
/// WHERE clause: post-filtering a page would return empty pages for rows beyond the first page.
/// </summary>
public readonly record struct AccessScope(DriverId? DriverId, ClientId? ClientId);
