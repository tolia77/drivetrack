using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Reviews;

namespace DriveTrack.Application.Reviews;

public sealed record ReviewSummary(
    int Id,
    int DeliveryId,
    int Rating,
    RatingBand Band,
    string Text,
    DateTimeOffset CreatedAt,
    DeliveryParty? Client,
    DeliveryParty? Driver);
