using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Abstractions.Persistence;

/// <summary>CreatedFrom is inclusive and CreatedBefore exclusive; a null OverdueAt lists every delivery.</summary>
public sealed record DeliveryListCriteria(
    int Offset,
    int Limit,
    DeliverySort? Sort,
    bool Descending,
    string? Driver,
    string? Client,
    string? Pickup,
    string? Dropoff,
    string? PackageDetails,
    string? DeliveryNotes,
    DeliveryStatus? Status,
    DateTimeOffset? CreatedFrom,
    DateTimeOffset? CreatedBefore,
    DateTimeOffset? OverdueAt);
