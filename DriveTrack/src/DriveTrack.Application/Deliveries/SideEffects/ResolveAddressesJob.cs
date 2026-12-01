namespace DriveTrack.Application.Deliveries.SideEffects;

public sealed record ResolveAddressesJob(int DeliveryId) : DeliverySideEffectJob(DeliveryId);
