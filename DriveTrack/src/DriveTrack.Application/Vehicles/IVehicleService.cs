using DriveTrack.Application.Common.Paging;

namespace DriveTrack.Application.Vehicles;

public interface IVehicleService
{
    Task<Common.Paging.Paged<VehicleSummary>> ListAsync(
        ListVehiclesQuery query,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<VehicleSummary>> ListAllAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<VehicleSummary>> ListUnassignedAsync(CancellationToken cancellationToken);

    Task<VehicleSummary> GetAsync(int id, CancellationToken cancellationToken);

    Task<VehicleSummary> CreateAsync(CreateVehicleCommand command, CancellationToken cancellationToken);

    Task<VehicleSummary> UpdateAsync(
        int id,
        UpdateVehicleCommand command,
        CancellationToken cancellationToken);

    Task DeleteAsync(int id, CancellationToken cancellationToken);
}
