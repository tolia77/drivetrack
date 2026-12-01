using DriveTrack.Domain.Reviews;

namespace DriveTrack.Application.Reviews;

// Deliberately has no driver fields: a client must never learn who carried their parcel.
public sealed record AuthoredReviewSummary(
    int Id,
    int DeliveryId,
    int Rating,
    RatingBand Band,
    string Text,
    DateTimeOffset CreatedAt);
