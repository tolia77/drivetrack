using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
[ApiController]
[Route("api/dispatchers")]
[Authorize]
public sealed class DispatchersController(IDispatcherAdministrationService dispatchers) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> CreateAsync(
        [FromBody] CreateDispatcherCommand command,
        CancellationToken cancellationToken)
    {
        var account = await dispatchers.CreateAsync(command, cancellationToken);

        return Created(
            new Uri("/api/dispatchers/" + account.UserId.Value.ToString(
                System.Globalization.CultureInfo.InvariantCulture), UriKind.Relative),
            account);
    }

    [HttpGet]
    public Task<Paged<DispatcherAccount>> ListAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        CancellationToken cancellationToken) =>
        dispatchers.ListAsync(
            new ListDispatchersQuery(
                offset ?? 0,
                limit ?? ListDispatchersQueryValidator.MaximumLimit,
                sort,
                desc ?? false),
            cancellationToken);

    [HttpGet("{id:int}")]
    public Task<DispatcherAccount> GetAsync(int id, CancellationToken cancellationToken) =>
        dispatchers.GetAsync(new UserId(id), cancellationToken);

    [HttpPatch("{id:int}")]
    public Task<DispatcherAccount> UpdateAsync(
        int id,
        [FromBody] UpdateDispatcherCommand command,
        CancellationToken cancellationToken) =>
        dispatchers.UpdateAsync(new UserId(id), command, cancellationToken);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await dispatchers.DeleteAsync(new UserId(id), cancellationToken);

        return NoContent();
    }
}
