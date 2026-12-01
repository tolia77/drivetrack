using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries.SideEffects;

public sealed record StatusChangedJob(int DeliveryId, DeliveryStatus Previous, DeliveryStatus Next)
    : DeliverySideEffectJob(DeliveryId);
