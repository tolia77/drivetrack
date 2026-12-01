using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Shifts;
using DriveTrack.Domain.Drivers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
// Start and end are their own routes so the instants come from the server's clock and cannot be backdated.
[ApiController]
[Route("api/shifts")]
[Authorize]
public sealed class ShiftsController(IShiftService shifts) : ControllerBase
{
    // A driver's own scope overrides driverId, so another driver's id cannot widen the list.
    [HttpGet]
    public Task<Paged<ShiftSummary>> ListAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] int? driverId,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        [FromQuery] string? search,
        [FromQuery] bool? open,
        CancellationToken cancellationToken) =>
        shifts.ListAsync(
            new ListShiftsQuery(
                offset ?? 0,
                limit ?? ListShiftsQueryValidator.MaximumLimit,
                driverId,
                sort,
                desc ?? false,
                search,
                open ?? false),
            cancellationToken);

    [HttpGet("{id:int}")]
    public Task<ShiftSummary> GetAsync(int id, CancellationToken cancellationToken) =>
        shifts.GetAsync(id, cancellationToken);

    [HttpGet("on-duty")]
    public Task<IReadOnlyList<DriverId>> ListOnDutyAsync(CancellationToken cancellationToken) =>
        shifts.ListOnDutyDriverIdsAsync(cancellationToken);

    [HttpPost]
    public Task<ShiftSummary> CreateAsync(
        [FromBody] CreateShiftCommand command,
        CancellationToken cancellationToken) =>
        shifts.CreateAsync(command, cancellationToken);

    [HttpPost("start")]
    public Task<ShiftSummary> StartAsync(
        [FromBody] StartShiftCommand command,
        CancellationToken cancellationToken) =>
        shifts.StartAsync(command, cancellationToken);

    [HttpPost("end")]
    public Task<ShiftSummary> EndAsync(
        [FromBody] EndShiftCommand command,
        CancellationToken cancellationToken) =>
        shifts.EndAsync(command, cancellationToken);

    [HttpPut("{id:int}")]
    public Task<ShiftSummary> UpdateAsync(
        int id,
        [FromBody] UpdateShiftCommand command,
        CancellationToken cancellationToken) =>
        shifts.UpdateAsync(id, command, cancellationToken);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await shifts.DeleteAsync(id, cancellationToken);

        return NoContent();
    }
}
