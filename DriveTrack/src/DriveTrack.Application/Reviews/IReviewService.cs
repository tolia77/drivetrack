using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Reviews;

public interface IReviewService
{
    Task<AuthoredReviewSummary> CreateAsync(
        CreateReviewCommand command,
        CancellationToken cancellationToken);

    Task<Common.Paging.Paged<ReviewSummary>> ListAsync(
        ListReviewsQuery query,
        CancellationToken cancellationToken);

    Task<Common.Paging.Paged<AuthoredReviewSummary>> ListMineAsync(
        ListReviewsQuery query,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AuthoredReviewSummary>> ListAllMineAsync(CancellationToken cancellationToken);

    Task<AuthoredReviewSummary> UpdateAsync(
        int id,
        UpdateReviewCommand command,
        CancellationToken cancellationToken);

    Task DeleteAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<DriverRating>> ListDriverRatingsAsync(
        IReadOnlyCollection<DriverId> driverIds,
        CancellationToken cancellationToken);
}
