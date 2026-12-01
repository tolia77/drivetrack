namespace DriveTrack.Application.Deliveries.SideEffects;

// Carries the id, not the entity: the loading scope is disposed by the time the job runs.
public abstract record DeliverySideEffectJob(int DeliveryId);
