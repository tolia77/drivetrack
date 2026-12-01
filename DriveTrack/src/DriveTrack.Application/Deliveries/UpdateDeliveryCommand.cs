using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Deliveries;

public sealed record UpdateDeliveryCommand(
    Optional<LocationInput> Pickup,
    Optional<LocationInput> Dropoff,
    Optional<string> PackageDetails,
    Optional<decimal> PackageWeightKg,
    Optional<string?> DeliveryNotes,
    Optional<DateTimeOffset?> WindowEarliestAt,
    Optional<DateTimeOffset?> WindowLatestAt,
    Optional<int?> DriverId,
    Optional<int?> ClientId)
{
    // Absent fields filled from the stored row; the validator and the capacity check judge this merged state.
    internal UpdateDeliveryCommand MergedOnto(Delivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        return new UpdateDeliveryCommand(
            Optional<LocationInput>.Present(Pickup.Or(Coordinates(delivery.PickupLocation))),
            Optional<LocationInput>.Present(Dropoff.Or(Coordinates(delivery.DropoffLocation))),
            Optional<string>.Present(PackageDetails.Or(delivery.PackageDetails)),
            Optional<decimal>.Present(PackageWeightKg.Or(delivery.PackageWeightKg)),
            Optional<string?>.Present(DeliveryNotes.Or(delivery.DeliveryNotes)),
            Optional<DateTimeOffset?>.Present(WindowEarliestAt.Or(delivery.WindowEarliestAt)),
            Optional<DateTimeOffset?>.Present(WindowLatestAt.Or(delivery.WindowLatestAt)),
            Optional<int?>.Present(DriverId.Or(delivery.DriverId?.Value)),
            Optional<int?>.Present(ClientId.Or(delivery.ClientId?.Value)));
    }

    private static LocationInput Coordinates(Domain.Common.Location location) =>
        new(location.Latitude, location.Longitude);
}
