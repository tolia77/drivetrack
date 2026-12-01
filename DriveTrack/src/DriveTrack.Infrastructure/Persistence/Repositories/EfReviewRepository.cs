using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Reviews;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfReviewRepository(AppDbContext context) : IReviewRepository
{
    public Task<Review?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        context.Reviews.FirstOrDefaultAsync(review => review.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Review>> ListAsync(
        AccessScope scope,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        var rows = context.Reviews.AsNoTracking();

        // Scope is applied before OFFSET and LIMIT, never to the materialized page.
        if (scope.ClientId is { } clientId)
        {
            rows = rows.Where(review => review.ClientId == clientId);
        }

        if (scope.DriverId is { } driverId)
        {
            rows = rows.Where(review => context.Deliveries
                .Any(delivery => delivery.Id == review.DeliveryId && delivery.DriverId == driverId));
        }

        // Newest first so recent reviews are on the first page; the id alone is a total order.
        return await rows
            .OrderByDescending(review => review.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public Task<Paged<Review>> ListPageAsync(
        AccessScope scope,
        ListReviewsQuery query,
        ReviewSort? sort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var reviews = Scoped(context.Reviews.AsNoTracking(), scope);
        var descending = query.Descending;

        // (int)(object) is the one translatable spelling of the integer behind a typed id.
        return reviews.ToPageAsync(
            rows => sort switch
            {
                ReviewSort.Delivery => rows.SortBy(review => review.DeliveryId, descending)
                    .ThenSortBy(review => review.Id, descending),
                ReviewSort.Client => rows
                    .SortBy(
                        review => context.Clients
                            .Where(client => client.Id == review.ClientId)
                            .Join(
                                context.Users,
                                client => (int)(object)client.UserId,
                                user => user.Id,
                                (client, user) => user)
                            .Select(AccountNames.Display)
                            .FirstOrDefault() ?? string.Empty,
                        descending)
                    .ThenSortBy(review => review.Id, descending),
                ReviewSort.Driver => rows
                    .SortBy(
                        review => context.Deliveries
                            .Where(delivery => delivery.Id == review.DeliveryId)
                            .Join(
                                context.Drivers,
                                delivery => delivery.DriverId,
                                driver => (DriverId?)driver.Id,
                                (delivery, driver) => driver)
                            .Join(
                                context.Users,
                                driver => (int)(object)driver.UserId,
                                user => user.Id,
                                (driver, user) => user)
                            .Select(AccountNames.Display)
                            .FirstOrDefault() ?? string.Empty,
                        descending)
                    .ThenSortBy(review => review.Id, descending),
                ReviewSort.Rating => rows.SortBy(review => review.Rating, descending)
                    .ThenSortBy(review => review.Id, descending),
                ReviewSort.CreatedAt => rows.SortBy(review => review.CreatedAt, descending)
                    .ThenSortBy(review => review.Id, descending),

                _ => rows.SortBy(review => review.Id, !descending),
            },
            query.Offset,
            query.Limit,
            cancellationToken);
    }

    public async Task<IReadOnlyList<Review>> ListAllAsync(
        AccessScope scope,
        CancellationToken cancellationToken) =>
        await Scoped(context.Reviews.AsNoTracking(), scope)
            .OrderByDescending(review => review.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DriverRating>> ListDriverRatingsAsync(
        IReadOnlyCollection<DriverId> driverIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(driverIds);

        if (driverIds.Count == 0)
        {
            // PostgreSQL cannot run an empty IN () clause.
            return [];
        }

        var rows = await context.Reviews
            .AsNoTracking()
            .Join(
                context.Deliveries,
                review => review.DeliveryId,
                delivery => delivery.Id,
                (review, delivery) => new { delivery.DriverId, review.Rating })
            .Where(row => row.DriverId != null && driverIds.Contains(row.DriverId.Value))
            .GroupBy(row => row.DriverId!.Value)
            .Select(group => new
            {
                DriverId = group.Key,
                Average = group.Average(row => (double)row.Rating),
                ReviewCount = group.Count(),
            })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new DriverRating(row.DriverId, row.Average, row.ReviewCount))];
    }

    public void Add(Review review) => context.Reviews.Add(review);

    public void Remove(Review review) => context.Reviews.Remove(review);

    private IQueryable<Review> Scoped(IQueryable<Review> rows, AccessScope scope)
    {
        if (scope.ClientId is { } clientId)
        {
            rows = rows.Where(review => review.ClientId == clientId);
        }

        if (scope.DriverId is { } driverId)
        {
            rows = rows.Where(review => context.Deliveries
                .Any(delivery => delivery.Id == review.DeliveryId && delivery.DriverId == driverId));
        }

        return rows;
    }
}
