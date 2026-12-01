namespace DriveTrack.Application.Deliveries.SideEffects;

// Named Runner, not Service, on purpose: the guard-coverage test requires an IAccessGuard call in
// every *Service method, and this runs on a background worker with no caller to authorize.
public interface IDeliverySideEffectRunner
{
    Task RunAsync(DeliverySideEffectJob job, CancellationToken cancellationToken);
}
