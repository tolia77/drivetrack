using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Vehicles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
[ApiController]
[Route("api/vehicles")]
[Authorize]
public sealed class VehiclesController(IVehicleService vehicles) : ControllerBase
{
    [HttpGet]
    public Task<Paged<VehicleSummary>> ListAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        [FromQuery] string? search,
        CancellationToken cancellationToken) =>
        vehicles.ListAsync(
            new ListVehiclesQuery(
                offset ?? 0,
                limit ?? ListVehiclesQueryValidator.MaximumLimit,
                sort,
                desc ?? false,
                search),
            cancellationToken);

    [HttpGet("unassigned")]
    public Task<IReadOnlyList<VehicleSummary>> ListUnassignedAsync(CancellationToken cancellationToken) =>
        vehicles.ListUnassignedAsync(cancellationToken);

    [HttpGet("{id:int}")]
    public Task<VehicleSummary> GetAsync(int id, CancellationToken cancellationToken) =>
        vehicles.GetAsync(id, cancellationToken);

    [HttpPost]
    public Task<VehicleSummary> CreateAsync(
        [FromBody] CreateVehicleCommand command,
        CancellationToken cancellationToken) =>
        vehicles.CreateAsync(command, cancellationToken);

    [HttpPut("{id:int}")]
    public Task<VehicleSummary> UpdateAsync(
        int id,
        [FromBody] UpdateVehicleCommand command,
        CancellationToken cancellationToken) =>
        vehicles.UpdateAsync(id, command, cancellationToken);

    [HttpDelete("{id:int}")]
    public Task DeleteAsync(int id, CancellationToken cancellationToken) =>
        vehicles.DeleteAsync(id, cancellationToken);
}
