using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Vehicles;
using FluentValidation;

namespace DriveTrack.Application.Vehicles;

// Each public method calls the guard inline: the coverage gate reads each method's IL and does not follow helpers.
// RequireRole(Dispatcher) also admits admins; the guard applies the admin override.
public sealed class VehicleService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    IValidator<ListVehiclesQuery> listValidator,
    IValidator<CreateVehicleCommand> createValidator,
    IValidator<UpdateVehicleCommand> updateValidator) : IVehicleService
{
    public async Task<Paged<VehicleSummary>> ListAsync(
        ListVehiclesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        accessGuard.RequireRole(UserRole.Dispatcher);

        await listValidator.EnsureValidAsync(query, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var vehicles = await unitOfWork.Vehicles.ListAsync(
            query,
            ListSort.Parse<VehicleSort>(query.Sort),
            cancellationToken);

        return vehicles.Map(Summary);
    }

    public async Task<IReadOnlyList<VehicleSummary>> ListAllAsync(CancellationToken cancellationToken)
    {
        accessGuard.RequireRole(UserRole.Dispatcher);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var vehicles = await unitOfWork.Vehicles.ListAllAsync(cancellationToken);

        return [.. vehicles.Select(Summary)];
    }

    public async Task<IReadOnlyList<VehicleSummary>> ListUnassignedAsync(CancellationToken cancellationToken)
    {
        accessGuard.RequireRole(UserRole.Dispatcher);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var vehicles = await unitOfWork.Vehicles.ListUnassignedAsync(cancellationToken);

        return [.. vehicles.Select(Summary)];
    }

    public async Task<VehicleSummary> GetAsync(int id, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var vehicle = await unitOfWork.Vehicles.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireRole(UserRole.Dispatcher);

        return Summary(vehicle ?? throw NotFoundException.For("vehicle", id));
    }

    public async Task<VehicleSummary> CreateAsync(
        CreateVehicleCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        accessGuard.RequireRole(UserRole.Dispatcher);

        await createValidator.EnsureValidAsync(command, cancellationToken);

        var plate = NormalizePlate(command.LicensePlate!);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        await RefuseDuplicatePlateAsync(unitOfWork, plate, keeping: null, cancellationToken);

        var vehicle = new Vehicle
        {
            Model = command.Model!.Trim(),
            LicensePlate = plate,
            CapacityKg = command.CapacityKg,
            Mileage = command.Mileage,
            NextMaintenanceDate = command.NextMaintenanceDate,
        };

        unitOfWork.Vehicles.Add(vehicle);

        await unitOfWork.CommitAsync(cancellationToken);

        return Summary(vehicle);
    }

    public async Task<VehicleSummary> UpdateAsync(
        int id,
        UpdateVehicleCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var vehicle = await unitOfWork.Vehicles.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireRole(UserRole.Dispatcher);

        if (vehicle is null)
        {
            throw NotFoundException.For("vehicle", id);
        }

        var merged = command.MergedOnto(vehicle);

        await updateValidator.EnsureValidAsync(merged, cancellationToken);

        var plate = NormalizePlate(merged.LicensePlate.Value!);

        await RefuseDuplicatePlateAsync(unitOfWork, plate, keeping: vehicle.Id, cancellationToken);

        // Lowering the held vehicle's capacity can break the capacity rule too; check only when it changed.
        if (merged.CapacityKg.Value != vehicle.CapacityKg
            && await unitOfWork.Vehicles.FindHolderAsync(vehicle.Id, cancellationToken) is { } holder)
        {
            await DeliveryCapacity.EnsureDriverStillFitsAsync(
                unitOfWork,
                holder,
                merged.CapacityKg.Value,
                cancellationToken);
        }

        vehicle.Model = merged.Model.Value!.Trim();
        vehicle.LicensePlate = plate;
        vehicle.CapacityKg = merged.CapacityKg.Value;
        vehicle.Mileage = merged.Mileage.Value;

        vehicle.NextMaintenanceDate = merged.NextMaintenanceDate.Value;

        await unitOfWork.CommitAsync(cancellationToken);

        return Summary(vehicle);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var vehicle = await unitOfWork.Vehicles.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireRole(UserRole.Dispatcher);

        if (vehicle is null)
        {
            throw NotFoundException.For("vehicle", id);
        }

        // Refuse rather than let the schema's SetNull silently strand the holding driver.
        var holder = await unitOfWork.Vehicles.FindHolderAsync(vehicle.Id, cancellationToken);

        if (holder is { } driverId)
        {
            throw new ConflictException(
                ErrorCode.FLEET_VEHICLE_IN_USE,
                "Vehicle " + vehicle.Id.ToString(CultureInfo.InvariantCulture)
                    + " is held by driver "
                    + driverId.Value.ToString(CultureInfo.InvariantCulture)
                    + " and cannot be deleted until that driver is unassigned.");
        }

        unitOfWork.Vehicles.Remove(vehicle);

        await unitOfWork.CommitAsync(cancellationToken);
    }

    // Upper-cased on write so the case-sensitive unique index enforces case-insensitive uniqueness.
    private static string NormalizePlate(string licensePlate) =>
        licensePlate.Trim().ToUpperInvariant();

    private static async Task RefuseDuplicatePlateAsync(
        IUnitOfWork unitOfWork,
        string licensePlate,
        int? keeping,
        CancellationToken cancellationToken)
    {
        var holder = await unitOfWork.Vehicles.FindByLicensePlateAsync(licensePlate, cancellationToken);

        if (holder is null || holder.Id == keeping)
        {
            return;
        }

        throw new ConflictException(
            ErrorCode.FLEET_LICENSE_PLATE_IN_USE,
            "Licence plate '" + licensePlate + "' is already carried by vehicle "
                + holder.Id.ToString(CultureInfo.InvariantCulture) + ".");
    }

    private static VehicleSummary Summary(Vehicle vehicle) =>
        new(
            vehicle.Id,
            vehicle.Model,
            vehicle.LicensePlate,
            vehicle.CapacityKg,
            vehicle.Mileage,
            vehicle.NextMaintenanceDate);
}
