using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
[ApiController]
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController(INotificationLogService notifications) : ControllerBase
{
    [HttpGet]
    public Task<Paged<NotificationAttemptSummary>> ListAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        CancellationToken cancellationToken) =>
        notifications.ListAsync(
            new ListNotificationAttemptsQuery(
                offset ?? 0,
                limit ?? ListNotificationAttemptsQueryValidator.MaximumLimit,
                sort,
                desc ?? false),
            cancellationToken);
}
