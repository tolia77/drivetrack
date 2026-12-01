using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Reviews;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;

namespace DriveTrack.Application.Abstractions.Persistence;

public interface IReviewRepository
{
    Task<Review?> GetByIdAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Review>> ListAsync(
        AccessScope scope,
        int offset,
        int limit,
        CancellationToken cancellationToken);

    Task<Paged<Review>> ListPageAsync(
        AccessScope scope,
        ListReviewsQuery query,
        ReviewSort? sort,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Review>> ListAllAsync(AccessScope scope, CancellationToken cancellationToken);

    /// <summary>A driver with no reviews is absent from the result, not zero.</summary>
    Task<IReadOnlyList<DriverRating>> ListDriverRatingsAsync(
        IReadOnlyCollection<DriverId> driverIds,
        CancellationToken cancellationToken);

    void Add(Review review);

    void Remove(Review review);
}
