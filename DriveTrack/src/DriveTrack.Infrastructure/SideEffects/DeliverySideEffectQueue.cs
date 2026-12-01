using System.Threading.Channels;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.SideEffects;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Infrastructure.SideEffects;

/// <summary>
/// Unbounded on purpose: a full bounded channel would either block the delivery write or drop a
/// notification. It holds at most a couple of small jobs per delivery operation.
/// </summary>
public sealed class DeliverySideEffectQueue : IDeliverySideEffects
{
    private readonly Channel<DeliverySideEffectJob> _channel =
        Channel.CreateUnbounded<DeliverySideEffectJob>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });

    private readonly Lock _gate = new();

    private int _outstanding;

    // Null while idle, so an idle queue allocates nothing.
    private TaskCompletionSource? _drained;

    public ChannelReader<DeliverySideEffectJob> Reader => _channel.Reader;

    public void ResolveAddresses(int deliveryId) =>
        Enqueue(new ResolveAddressesJob(deliveryId));

    public void NotifyStatusChanged(int deliveryId, DeliveryStatus previous, DeliveryStatus next) =>
        Enqueue(new StatusChangedJob(deliveryId, previous, next));

    public void Completed()
    {
        TaskCompletionSource? drained = null;

        lock (_gate)
        {
            if (_outstanding > 0 && --_outstanding == 0)
            {
                drained = _drained;
                _drained = null;
            }
        }

        // Outside the lock, so released continuations cannot deadlock on the gate.
        drained?.TrySetResult();
    }

    // For tests: wait on the queue's own signal instead of sleeping.
    public Task WhenIdleAsync(CancellationToken cancellationToken)
    {
        Task drained;

        lock (_gate)
        {
            if (_outstanding == 0)
            {
                return Task.CompletedTask;
            }

            _drained ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            drained = _drained.Task;
        }

        return drained.WaitAsync(cancellationToken);
    }

    private void Enqueue(DeliverySideEffectJob job)
    {
        lock (_gate)
        {
            // Counted before writing, so a fast worker cannot drive the count below zero.
            _outstanding++;
        }

        if (!_channel.Writer.TryWrite(job))
        {
            // Unreachable, but a counted unqueued job would hang WhenIdleAsync forever.
            Completed();
        }
    }
}
