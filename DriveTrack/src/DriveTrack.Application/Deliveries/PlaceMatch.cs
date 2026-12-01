using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;

namespace DriveTrack.Application.Deliveries;

public sealed record PlaceMatch(string Address, MapLocation Point);
