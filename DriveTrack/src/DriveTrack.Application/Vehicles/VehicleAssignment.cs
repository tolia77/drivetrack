using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Vehicles;

// Writes inside the caller's unit of work so a driver created with a vehicle commits once.
// Callers have already run the access guard.
internal static class VehicleAssignment
{
    public static async Task ApplyAsync(
        IUnitOfWork unitOfWork,
        Driver driver,
        int? vehicleId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(driver);

        if (vehicleId is null)
        {
            // Unassignment deliberately skips the capacity check.
            driver.VehicleId = null;

            // Clear the navigation too, or a summary mapped from it would still name the vehicle.
            driver.Vehicle = null;

            return;
        }

        var vehicle = await unitOfWork.Vehicles.GetByIdAsync(vehicleId.Value, cancellationToken)
            ?? throw NotFoundException.For("vehicle", vehicleId.Value);

        var holder = await unitOfWork.Vehicles.FindHolderAsync(vehicle.Id, cancellationToken);

        // The driver's own vehicle is a no-op; a new driver's default id never matches a holder.
        if (holder is { } existing && existing != driver.Id)
        {
            throw new ConflictException(
                ErrorCode.FLEET_VEHICLE_ALREADY_ASSIGNED,
                "Vehicle " + vehicle.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is already held by driver "
                    + existing.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        }

        // Inside the caller's scope, so a refusal rolls back the whole driver update.
        await DeliveryCapacity.EnsureDriverStillFitsAsync(
            unitOfWork,
            driver.Id,
            vehicle.CapacityKg,
            cancellationToken);

        driver.VehicleId = vehicle.Id;
        driver.Vehicle = vehicle;

        // The filtered unique index on drivers.vehicle_id is the race backstop (unique violation, 409).
    }
}
