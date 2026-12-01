using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Profile;
using DriveTrack.Domain.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
[ApiController]
[Route("api/users")]
[Authorize]
public sealed class UsersController(IUserService users) : ControllerBase
{
    [HttpGet("{id:int}")]
    public Task<UserProfile> GetAsync(int id, CancellationToken cancellationToken) =>
        users.GetProfileAsync(new UserId(id), cancellationToken);

    [HttpPatch("{id:int}")]
    public Task<UserProfile> UpdateAsync(
        int id,
        [FromBody] UpdateProfileCommand command,
        CancellationToken cancellationToken) =>
        users.UpdateProfileAsync(new UserId(id), command, cancellationToken);

    [HttpPost("{id:int}/password")]
    public async Task<IActionResult> ChangePasswordAsync(
        int id,
        [FromBody] ChangePasswordCommand command,
        CancellationToken cancellationToken)
    {
        await users.ChangePasswordAsync(new UserId(id), command, cancellationToken);

        return NoContent();
    }

    [HttpPost("{id:int}/email")]
    public Task<UserProfile> ChangeEmailAsync(
        int id,
        [FromBody] ChangeEmailCommand command,
        CancellationToken cancellationToken) =>
        users.ChangeEmailAsync(new UserId(id), command, cancellationToken);
}
