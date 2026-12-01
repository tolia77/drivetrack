using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using FluentValidation;

namespace DriveTrack.Application.Reviews;

// Every public method calls IAccessGuard inline: GuardCoverageTests reads each method's own IL and
// does not follow calls into helpers.
public sealed class ReviewService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    IDeliveryService deliveries,
    TimeProvider timeProvider,
    IValidator<CreateReviewCommand> createValidator,
    IValidator<ReviewState> stateValidator,
    IValidator<ListReviewsQuery> listValidator) : IReviewService
{
    public async Task<AuthoredReviewSummary> CreateAsync(
        CreateReviewCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var clientId = accessGuard.RequireReviewAuthor();

        var delivery = await deliveries.GetMineAsync(command.DeliveryId, cancellationToken);

        if (delivery.Status is not (DeliveryStatus.Delivered or DeliveryStatus.Failed))
        {
            throw new DomainRuleException(
                ErrorCode.REVIEW_DELIVERY_NOT_COMPLETED,
                "Delivery " + delivery.Id.ToString(CultureInfo.InvariantCulture)
                    + " is " + delivery.Status + " and has not been carried, so it cannot be reviewed.");
        }

        var trimmed = command.Trimmed();

        await createValidator.EnsureValidAsync(trimmed, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var review = new Review
        {
            DeliveryId = delivery.Id,
            ClientId = clientId,
            Rating = trimmed.Rating,

            Text = trimmed.Text!,

            CreatedAt = timeProvider.GetUtcNow(),
        };

        unitOfWork.Reviews.Add(review);

        // No prior existence check: ix_reviews_delivery_id decides a race and the loser gets a 409.
        await unitOfWork.CommitAsync(cancellationToken);

        return Authored(review);
    }

    public async Task<Paged<ReviewSummary>> ListAsync(
        ListReviewsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        accessGuard.RequireRole(UserRole.Dispatcher);

        // Scope still comes from the guard even though it is always unrestricted on this route.
        var scope = accessGuard.RequireScope();

        await listValidator.EnsureValidAsync(query, cancellationToken);

        Paged<Review> reviews;

        // An explicit block so this unit of work is closed before the delivery service opens its own.
        await using (var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            reviews = await unitOfWork.Reviews.ListPageAsync(
                scope,
                query,
                ListSort.Parse<ReviewSort>(query.Sort),
                cancellationToken);
        }

        // Parties fetched once per page: per-row GetAsync would open a unit of work and read whole rosters each time.
        var byDeliveryId = (await deliveries.ListByIdsAsync(
                [.. reviews.Items.Select(review => review.DeliveryId).Distinct()],
                cancellationToken))
            .ToDictionary(delivery => delivery.Id);

        return reviews.Map(review =>
            {
                // A delivery deleted mid-page leaves its review's parties unresolved rather than failing the list.
                var delivery = byDeliveryId.GetValueOrDefault(review.DeliveryId);

                return new ReviewSummary(
                    review.Id,
                    review.DeliveryId,
                    review.Rating,
                    RatingScale.Band(review.Rating),
                    review.Text,
                    review.CreatedAt,
                    delivery?.Client,
                    delivery?.Driver);
            });
    }

    public async Task<Paged<AuthoredReviewSummary>> ListMineAsync(
        ListReviewsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // Not RequireScope: it would hand dispatchers and admins every review under "mine".
        var clientId = accessGuard.RequireReviewAuthor();

        await listValidator.EnsureValidAsync(query, cancellationToken);

        var sort = ListSort.Parse<ReviewSort>(query.Sort);

        if (sort is ReviewSort.Client or ReviewSort.Driver)
        {
            throw new Common.Errors.ValidationException(
                ErrorCode.COMMON_VALIDATION_FAILED,
                "An author's own reviews cannot be sorted by a party's name.",
                [new FieldError(nameof(ListReviewsQuery.Sort), nameof(ErrorCode.COMMON_SORT_INVALID))]);
        }

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var reviews = await unitOfWork.Reviews.ListPageAsync(
            new AccessScope(null, clientId),
            query,
            sort,
            cancellationToken);

        return reviews.Map(Authored);
    }

    public async Task<IReadOnlyList<AuthoredReviewSummary>> ListAllMineAsync(
        CancellationToken cancellationToken)
    {
        var clientId = accessGuard.RequireReviewAuthor();

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var reviews = await unitOfWork.Reviews.ListAllAsync(
            new AccessScope(null, clientId),
            cancellationToken);

        return [.. reviews.Select(Authored)];
    }

    public async Task<AuthoredReviewSummary> UpdateAsync(
        int id,
        UpdateReviewCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var review = await unitOfWork.Reviews.GetByIdAsync(id, cancellationToken);

        // A missing review reaches the guard as null, so a caller who may not touch it can't learn it exists.
        accessGuard.RequireReviewOwner(review?.ClientId);

        if (review is null)
        {
            throw NotFoundException.For("review", id);
        }

        // Validate the merged state, so a rating-only edit isn't refused for carrying no text.
        var merged = command.MergedOnto(review);

        await stateValidator.EnsureValidAsync(merged, cancellationToken);

        review.Rating = merged.Rating;
        review.Text = merged.Text!;

        await unitOfWork.CommitAsync(cancellationToken);

        return Authored(review);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var review = await unitOfWork.Reviews.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireReviewOwner(review?.ClientId);

        if (review is null)
        {
            throw NotFoundException.For("review", id);
        }

        unitOfWork.Reviews.Remove(review);

        await unitOfWork.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DriverRating>> ListDriverRatingsAsync(
        IReadOnlyCollection<DriverId> driverIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(driverIds);

        // Guard before the early return, so asking about nobody can't skip it.
        accessGuard.RequireRole(UserRole.Dispatcher);

        if (driverIds.Count == 0)
        {
            return [];
        }

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        return await unitOfWork.Reviews.ListDriverRatingsAsync(driverIds, cancellationToken);
    }

    private static AuthoredReviewSummary Authored(Review review) =>
        new(
            review.Id,
            review.DeliveryId,
            review.Rating,
            RatingScale.Band(review.Rating),
            review.Text,
            review.CreatedAt);
}
