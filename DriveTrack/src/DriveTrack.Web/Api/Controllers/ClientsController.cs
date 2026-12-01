using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
[ApiController]
[Route("api/clients")]
[Authorize]
public sealed class ClientsController(IClientAdministrationService clients) : ControllerBase
{
    [HttpGet]
    public Task<Paged<ClientAccount>> ListAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        CancellationToken cancellationToken) =>
        clients.ListAsync(
            new ListClientsQuery(
                offset ?? 0,
                limit ?? ListClientsQueryValidator.MaximumLimit,
                sort,
                desc ?? false),
            cancellationToken);

    [HttpGet("{id:int}")]
    public Task<ClientAccount> GetAsync(int id, CancellationToken cancellationToken) =>
        clients.GetAsync(new UserId(id), cancellationToken);

    [HttpPatch("{id:int}")]
    public Task<ClientAccount> UpdateAsync(
        int id,
        [FromBody] UpdateClientCommand command,
        CancellationToken cancellationToken) =>
        clients.UpdateAsync(new UserId(id), command, cancellationToken);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await clients.DeleteAsync(new UserId(id), cancellationToken);

        return NoContent();
    }
}
