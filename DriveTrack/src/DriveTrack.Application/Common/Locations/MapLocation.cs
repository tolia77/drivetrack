namespace DriveTrack.Application.Common.Locations;

/// <summary>Get-only properties so a <c>with</c> expression cannot bypass the range checks.</summary>
public readonly record struct MapLocation
{
    public MapLocation(double latitude, double longitude)
    {
        // Negated range so NaN is rejected too.
        if (!(latitude >= -90 && latitude <= 90))
        {
            throw new ArgumentOutOfRangeException(
                nameof(latitude),
                latitude,
                "Latitude must be between -90 and 90 decimal degrees.");
        }

        if (!(longitude >= -180 && longitude <= 180))
        {
            throw new ArgumentOutOfRangeException(
                nameof(longitude),
                longitude,
                "Longitude must be between -180 and 180 decimal degrees.");
        }

        Latitude = latitude;
        Longitude = longitude;
    }

    public double Latitude { get; }

    public double Longitude { get; }

    public void Deconstruct(out double latitude, out double longitude)
    {
        latitude = Latitude;
        longitude = Longitude;
    }
}
