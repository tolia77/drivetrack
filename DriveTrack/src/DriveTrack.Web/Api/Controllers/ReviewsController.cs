using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Reviews;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
[ApiController]
[Route("api/reviews")]
[Authorize]
public sealed class ReviewsController(IReviewService reviews) : ControllerBase
{
    [HttpGet]
    public Task<Paged<ReviewSummary>> ListAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        CancellationToken cancellationToken) =>
        reviews.ListAsync(
            new ListReviewsQuery(
                offset ?? 0,
                limit ?? ListReviewsQueryValidator.MaximumLimit,
                sort,
                desc ?? false),
            cancellationToken);

    [HttpGet("mine")]
    public Task<Paged<AuthoredReviewSummary>> ListMineAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        CancellationToken cancellationToken) =>
        reviews.ListMineAsync(
            new ListReviewsQuery(
                offset ?? 0,
                limit ?? ListReviewsQueryValidator.MaximumLimit,
                sort,
                desc ?? false),
            cancellationToken);

    [HttpPost]
    public Task<AuthoredReviewSummary> CreateAsync(
        [FromBody] CreateReviewCommand command,
        CancellationToken cancellationToken) =>
        reviews.CreateAsync(command, cancellationToken);

    [HttpPut("{id:int}")]
    public Task<AuthoredReviewSummary> UpdateAsync(
        int id,
        [FromBody] UpdateReviewCommand command,
        CancellationToken cancellationToken) =>
        reviews.UpdateAsync(id, command, cancellationToken);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await reviews.DeleteAsync(id, cancellationToken);

        return NoContent();
    }
}
