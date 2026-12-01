using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Deliveries;

internal static class DeliveryCapacity
{
    public static async Task EnsureDeliveryFitsAsync(
        IUnitOfWork unitOfWork,
        DriverId? driverId,
        decimal packageWeightKg,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);

        if (driverId is not { } assigned)
        {
            return;
        }

        var driver = await unitOfWork.Drivers.GetByIdAsync(assigned, cancellationToken);

        if (driver?.Vehicle is not { } vehicle || packageWeightKg <= vehicle.CapacityKg)
        {
            return;
        }

        throw Exceeded(packageWeightKg, vehicle.CapacityKg);
    }

    public static async Task EnsureDriverStillFitsAsync(
        IUnitOfWork unitOfWork,
        DriverId driverId,
        decimal capacityKg,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);

        var heaviest = await unitOfWork.Deliveries.FindHeaviestActiveWeightForDriverAsync(
            driverId,
            cancellationToken);

        if (heaviest is not { } weight || weight <= capacityKg)
        {
            return;
        }

        throw Exceeded(weight, capacityKg);
    }

    private static DomainRuleException Exceeded(decimal packageWeightKg, decimal capacityKg) =>
        new(
            ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY,
            "A delivery weighing "
                + packageWeightKg.ToString(CultureInfo.InvariantCulture)
                + " kg cannot be carried by a vehicle whose capacity is "
                + capacityKg.ToString(CultureInfo.InvariantCulture) + " kg.");
}
