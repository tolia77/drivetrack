using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Drivers;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Abstractions.Persistence;

public interface IDriverRepository
{
    /// <summary>
    /// Loads the vehicle too, so Drivers never touches <c>unitOfWork.Vehicles</c>, whose single owner
    /// is the one writer of <c>drivers.vehicle_id</c>.
    /// </summary>
    Task<Driver?> GetByIdAsync(DriverId id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Driver>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Oldest first by default; every order ends on the id so pages are stable.</summary>
    Task<Paged<DriverRow>> ListPageAsync(
        ListDriversQuery query,
        DriverSort? sort,
        CancellationToken cancellationToken);

    /// <summary>Exact match: callers pass the normalized number, which is the form stored.</summary>
    Task<Driver?> FindByLicenseNumberAsync(string licenseNumber, CancellationToken cancellationToken);

    void Add(Driver driver);
}
