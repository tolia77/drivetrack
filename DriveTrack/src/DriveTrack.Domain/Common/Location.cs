namespace DriveTrack.Domain.Common;

/// <summary>
/// An embedded value with no identity. <paramref name="Address"/> is only a cache of the last
/// geocode; the coordinates are authoritative.
/// </summary>
public sealed record Location(
    double Latitude,
    double Longitude,
    string? Address,
    DateTimeOffset? AddressResolvedAt);