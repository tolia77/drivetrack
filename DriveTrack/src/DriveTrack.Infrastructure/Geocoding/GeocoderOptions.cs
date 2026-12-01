namespace DriveTrack.Infrastructure.Geocoding;

/// <summary>Endpoints have no default on purpose: blank disables geocoding rather than calling a public service.</summary>
public sealed class GeocoderOptions
{
    public const string SectionName = "Geocoder";

    public const string TimeoutSecondsConfigurationKey = "Geocoder:TimeoutSeconds";

    public const string MinimumRequestIntervalMillisecondsConfigurationKey =
        "Geocoder:MinimumRequestIntervalMilliseconds";

    public const string EndpointConfigurationKey = "Geocoder:Endpoint";

    public const string SearchEndpointConfigurationKey = "Geocoder:SearchEndpoint";

    public string Endpoint { get; set; } = string.Empty;

    public string SearchEndpoint { get; set; } = string.Empty;

    /// <summary>Nominatim refuses requests without a User-Agent.</summary>
    public string UserAgent { get; set; } = "DriveTrack/1.0";

    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// Minimum gap between request starts; Nominatim's public policy is one per second. 0 disables
    /// pacing. Per process, so replicas each pace independently.
    /// </summary>
    public int MinimumRequestIntervalMilliseconds { get; set; } = 1000;
}
