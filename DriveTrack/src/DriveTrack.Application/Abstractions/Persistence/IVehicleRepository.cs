using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Vehicles;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Vehicles;

namespace DriveTrack.Application.Abstractions.Persistence;

/// <summary>Holds the driver-vehicle questions too: the Vehicles capability owns <c>drivers.vehicle_id</c>.</summary>
public interface IVehicleRepository
{
    Task<Vehicle?> GetByIdAsync(int id, CancellationToken cancellationToken);

    /// <summary>Oldest first by default; every order ends on the id so pages are stable.</summary>
    Task<Paged<Vehicle>> ListAsync(
        ListVehiclesQuery query,
        VehicleSort? sort,
        CancellationToken cancellationToken);

    /// <summary>Unpaged on purpose: the delivery form's capacity hint needs every vehicle.</summary>
    Task<IReadOnlyList<Vehicle>> ListAllAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Vehicle>> ListUnassignedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Pass the normalized plate. Returns the row, not a bool, so an update can tell its own plate from
    /// another vehicle's; the unique index is the race backstop.
    /// </summary>
    Task<Vehicle?> FindByLicensePlateAsync(string licensePlate, CancellationToken cancellationToken);

    Task<DriverId?> FindHolderAsync(int vehicleId, CancellationToken cancellationToken);

    /// <summary>Soonest maintenance first; vehicles with no date last.</summary>
    Task<IReadOnlyList<Vehicle>> ListByNextMaintenanceAsync(int limit, CancellationToken cancellationToken);

    void Add(Vehicle vehicle);

    void Remove(Vehicle vehicle);
}
