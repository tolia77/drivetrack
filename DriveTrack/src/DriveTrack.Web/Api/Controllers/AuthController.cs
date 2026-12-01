using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

[ApiController]
[Route("api/auth")]
[AllowAnonymous]
public sealed class AuthController(IUserService users) : ControllerBase
{
    [HttpPost("register")]
    public Task<AuthenticatedSession> RegisterAsync(
        [FromBody] RegisterClientCommand command,
        CancellationToken cancellationToken) =>
        users.RegisterClientAsync(command, cancellationToken);

    [HttpPost("sign-in")]
    public Task<AuthenticatedSession> SignInAsync(
        [FromBody] SignInCommand command,
        CancellationToken cancellationToken) =>
        users.SignInAsync(command, cancellationToken);
}
