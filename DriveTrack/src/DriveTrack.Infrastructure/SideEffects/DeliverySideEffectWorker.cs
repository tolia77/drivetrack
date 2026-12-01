using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.SideEffects;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DriveTrack.Infrastructure.SideEffects;

/// <summary>
/// Jobs run on this service's stopping token, never the request's (already cancelled by then).
/// A single loop keeps changes to one delivery in order.
/// </summary>
public sealed class DeliverySideEffectWorker(
    DeliverySideEffectQueue queue,
    IDeliverySideEffectRunner runner,
    IOptions<DeliverySideEffectWorkerOptions> options,
    ILogger<DeliverySideEffectWorker> logger) : BackgroundService
{
    // Backstop: SmtpClient.Timeout does not apply to SendMailAsync, so a silent relay would block
    // the single reader forever.
    private readonly TimeSpan _jobTimeout = options.Value.JobTimeout;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                deadline.CancelAfter(_jobTimeout);

                try
                {
                    await runner.RunAsync(job, deadline.Token);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // Shutdown, not a defect.
                }
                catch (Exception exception)
                {
                    // Must not escape: it would end the only reader and silently stop all later jobs.
                    logger.LogError(
                        exception,
                        "A delivery side effect of kind {Kind} for delivery {DeliveryId} failed.",
                        job.GetType().Name,
                        job.DeliveryId);
                }
                finally
                {
                    // Even after a throw, or WhenIdleAsync would hang.
                    queue.Completed();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown while idle; queued jobs are allowed to be lost.
        }
    }
}
