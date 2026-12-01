using DriveTrack.Application.Common;
using DriveTrack.Domain.Vehicles;

namespace DriveTrack.Application.Vehicles;

public sealed record UpdateVehicleCommand(
    Optional<string> Model,
    Optional<string> LicensePlate,
    Optional<decimal> CapacityKg,
    Optional<int> Mileage,
    Optional<DateOnly?> NextMaintenanceDate)
{
    /// <summary>Fills absent fields from the stored row. The validator reads this, so an omitted field is not judged empty.</summary>
    internal UpdateVehicleCommand MergedOnto(Vehicle vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);

        return new UpdateVehicleCommand(
            Optional<string>.Present(Model.Or(vehicle.Model)),
            Optional<string>.Present(LicensePlate.Or(vehicle.LicensePlate)),
            Optional<decimal>.Present(CapacityKg.Or(vehicle.CapacityKg)),
            Optional<int>.Present(Mileage.Or(vehicle.Mileage)),
            Optional<DateOnly?>.Present(NextMaintenanceDate.Or(vehicle.NextMaintenanceDate)));
    }
}
