using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;

namespace DriveTrack.Application.Deliveries;

// No driver, client or status by design: the client is the guard's answer, so the wire cannot set them.
public sealed record RequestDeliveryCommand(
    LocationInput? Pickup,
    LocationInput? Dropoff,
    string? PackageDetails,
    decimal PackageWeightKg,
    string? DeliveryNotes);
