using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Drivers;
using DriveTrack.Domain.Drivers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
[ApiController]
[Route("api/drivers")]
[Authorize]
public sealed class DriversController(IDriverService drivers) : ControllerBase
{
    [HttpGet]
    public Task<Paged<DriverSummary>> ListAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        [FromQuery] string? search,
        CancellationToken cancellationToken) =>
        drivers.ListAsync(
            new ListDriversQuery(
                offset ?? 0,
                limit ?? ListDriversQueryValidator.MaximumLimit,
                sort,
                desc ?? false,
                search),
            cancellationToken);

    [HttpGet("{id:int}")]
    public Task<DriverSummary> GetAsync(int id, CancellationToken cancellationToken) =>
        drivers.GetAsync(new DriverId(id), cancellationToken);

    [HttpPost]
    public Task<DriverSummary> CreateAsync(
        [FromBody] CreateDriverCommand command,
        CancellationToken cancellationToken) =>
        drivers.CreateAsync(command, cancellationToken);

    [HttpPut("{id:int}")]
    public Task<DriverSummary> UpdateAsync(
        int id,
        [FromBody] UpdateDriverCommand command,
        CancellationToken cancellationToken) =>
        drivers.UpdateAsync(new DriverId(id), command, cancellationToken);

    [HttpDelete("{id:int}")]
    public Task DeleteAsync(int id, CancellationToken cancellationToken) =>
        drivers.DeleteAsync(new DriverId(id), cancellationToken);
}
