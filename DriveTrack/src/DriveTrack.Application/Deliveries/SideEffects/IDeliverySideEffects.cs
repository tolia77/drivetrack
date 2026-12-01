using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries.SideEffects;

// void with no CancellationToken on purpose: callers must not await side effects, and the request
// token is cancelled as soon as the response is written.
public interface IDeliverySideEffects
{
    void ResolveAddresses(int deliveryId);

    void NotifyStatusChanged(int deliveryId, DeliveryStatus previous, DeliveryStatus next);
}
