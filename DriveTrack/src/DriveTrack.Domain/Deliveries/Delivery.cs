using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;

namespace DriveTrack.Domain.Deliveries;

public sealed class Delivery
{
    public int Id { get; set; }

    public ClientId? ClientId { get; set; }

    public DriverId? DriverId { get; set; }

    public required Location PickupLocation { get; set; }

    public required Location DropoffLocation { get; set; }

    public required string PackageDetails { get; set; }

    public decimal PackageWeightKg { get; set; }

    public string? DeliveryNotes { get; set; }

    public DateTimeOffset? WindowEarliestAt { get; set; }

    public DateTimeOffset? WindowLatestAt { get; set; }

    // Only TryChangeStatus writes this, so a delivery is always born Pending.
    public DeliveryStatus Status { get; private set; } = DeliveryStatus.Pending;

    public DateTimeOffset CreatedAt { get; set; }

    public ProofOfDelivery? ProofOfDelivery { get; set; }

    public Review? Review { get; set; }

    // The single lifecycle table. A status is never in its own list, so re-sending it is refused.
    public static IReadOnlyList<DeliveryStatus> NextStatuses(DeliveryStatus from) => from switch
    {
        DeliveryStatus.Pending => [DeliveryStatus.InTransit],
        DeliveryStatus.InTransit => [DeliveryStatus.Delivered, DeliveryStatus.Failed],

        // A failed attempt is retried by putting the parcel back on the road.
        DeliveryStatus.Failed => [DeliveryStatus.InTransit],

        // Terminal. A correction after this is a timeline note, not a status.
        DeliveryStatus.Delivered => [],

        _ => throw new ArgumentOutOfRangeException(
            nameof(from),
            from,
            "No lifecycle transition is declared for this status."),
    };

    // Returns false rather than throwing: Domain has no exception type, so the caller throws.
    public bool TryChangeStatus(DeliveryStatus next)
    {
        if (!NextStatuses(Status).Contains(next))
        {
            return false;
        }

        Status = next;

        return true;
    }

    // Deliberately no TimelineEntries collection: EF's client-side cascade would delete entries at
    // trigger depth 1, which the append-only guard rejects; the database cascade runs at depth 2.
}
