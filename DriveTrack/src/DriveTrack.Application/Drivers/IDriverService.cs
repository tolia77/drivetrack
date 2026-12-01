using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Drivers;

public interface IDriverService
{
    Task<Common.Paging.Paged<DriverSummary>> ListAsync(
        ListDriversQuery query,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DriverSummary>> ListAllAsync(CancellationToken cancellationToken);

    Task<DriverSummary> GetAsync(DriverId id, CancellationToken cancellationToken);

    Task<DriverSummary> CreateAsync(CreateDriverCommand command, CancellationToken cancellationToken);

    Task<DriverSummary> UpdateAsync(
        DriverId id,
        UpdateDriverCommand command,
        CancellationToken cancellationToken);

    Task DeleteAsync(DriverId id, CancellationToken cancellationToken);
}
