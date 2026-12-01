namespace DriveTrack.Application.Abstractions.Outbound;

// Never the reason an operation fails: an unavailable provider answers null or an empty list.
public interface IGeocoder
{
    Task<string?> DescribeAsync(double latitude, double longitude, CancellationToken cancellationToken);

    Task<IReadOnlyList<GeocodedPlace>> SearchAsync(string query, CancellationToken cancellationToken);
}
