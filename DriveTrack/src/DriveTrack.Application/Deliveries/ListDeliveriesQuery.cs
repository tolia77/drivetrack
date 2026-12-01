using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries;

public sealed record ListDeliveriesQuery(
    int Offset,
    int Limit,
    string? Sort = null,
    bool Descending = false,
    string? Driver = null,
    string? Client = null,
    string? Pickup = null,
    string? Dropoff = null,
    string? PackageDetails = null,
    string? DeliveryNotes = null,
    DeliveryStatus? Status = null,
    DateOnly? CreatedFrom = null,
    DateOnly? CreatedTo = null,
    bool OverdueOnly = false);

public enum DeliverySort
{
    // Near window bound, else the far one; deliveries with no window sort last in both directions.
    Window,

    Driver,

    Client,

    Pickup,

    Dropoff,

    PackageDetails,

    DeliveryNotes,

    // Lifecycle order, not alphabetical.
    Status,

    CreatedAt,
}
