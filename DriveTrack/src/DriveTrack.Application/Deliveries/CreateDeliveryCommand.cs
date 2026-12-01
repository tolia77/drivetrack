using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Deliveries;

public sealed record CreateDeliveryCommand(
    LocationInput? Pickup,
    LocationInput? Dropoff,
    string? PackageDetails,
    decimal PackageWeightKg,
    string? DeliveryNotes,
    DateTimeOffset? WindowEarliestAt,
    DateTimeOffset? WindowLatestAt,
    int? DriverId,
    int? ClientId);
