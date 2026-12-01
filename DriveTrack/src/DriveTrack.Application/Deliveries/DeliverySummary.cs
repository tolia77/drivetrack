using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries;

// A null Driver or Client means unassigned, never withheld; restricted roles get AssignedDeliverySummary.
public sealed record DeliverySummary(
    int Id,
    DeliveryParty? Driver,
    DeliveryParty? Client,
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
