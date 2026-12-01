using DriveTrack.Application.Deliveries;

namespace DriveTrack.Application.Reviews;

public sealed record ListReviewsQuery(
    int Offset,
    int Limit,
    string? Sort = null,
    bool Descending = false);

public enum ReviewSort
{
    Delivery,

    Client,

    Driver,

    Rating,

    CreatedAt,
}
