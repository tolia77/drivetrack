using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Shifts;

public interface IShiftService
{
    Task<Common.Paging.Paged<ShiftSummary>> ListAsync(
        ListShiftsQuery query,
        CancellationToken cancellationToken);

    Task<ShiftSummary> GetAsync(int id, CancellationToken cancellationToken);

    Task<ShiftSummary> StartAsync(StartShiftCommand command, CancellationToken cancellationToken);

    Task<ShiftSummary> EndAsync(EndShiftCommand command, CancellationToken cancellationToken);

    Task<ShiftSummary> CreateAsync(CreateShiftCommand command, CancellationToken cancellationToken);

    Task<ShiftSummary> UpdateAsync(
        int id,
        UpdateShiftCommand command,
        CancellationToken cancellationToken);

    Task DeleteAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<DriverId>> ListOnDutyDriverIdsAsync(CancellationToken cancellationToken);
}
