namespace DriveTrack.Application.Abstractions.Outbound;

public sealed record GeocodedPlace(string Address, double Latitude, double Longitude);
