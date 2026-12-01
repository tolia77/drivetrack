using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries;

// Deliberately has no party fields, so a counterparty's identity cannot reach a driver or client.
public sealed record AssignedDeliverySummary(
    int Id,
    LocationView Pickup,
    LocationView Dropoff,
    string PackageDetails,
    decimal PackageWeightKg,
    string? DeliveryNotes,
    DateTimeOffset? WindowEarliestAt,
    DateTimeOffset? WindowLatestAt,
    DeliveryStatus Status,
    DateTimeOffset CreatedAt,
    bool IsOverdue);
