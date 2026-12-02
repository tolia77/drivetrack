using DriveTrack.Application.Deliveries.Proof;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DriveTrack.Infrastructure.Objects;

/// <summary>
/// Runs the proof asset sweep on a timer. A failed run is logged and the loop carries on, so the next
/// run retries; only shutdown ends it.
/// </summary>
public sealed class ProofAssetSweepWorker(
    IProofAssetSweeper sweeper,
    IOptions<ProofAssetSweepOptions> options,
    TimeProvider timeProvider,
    ILogger<ProofAssetSweepWorker> logger) : BackgroundService
{
    private readonly ProofAssetSweepOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(_options.FirstRunDelay, timeProvider, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(stoppingToken);

                await Task.Delay(_options.Interval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown, not a defect.
        }
    }

    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            var result = await sweeper.SweepAsync(_options.Grace, stoppingToken);

            foreach (var failure in result.Failures)
            {
                logger.LogWarning(
                    failure.Exception,
                    "The proof asset sweep could not delete {Key}; the next run retries it.",
                    failure.Key);
            }

            logger.LogInformation(
                "The proof asset sweep listed {Listed} objects, kept {Kept}, deleted {Deleted} "
                    + "and failed to delete {Failed}.",
                result.Listed,
                result.Kept,
                result.Deleted,
                result.Failures.Count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Must not escape: it would end the loop and no later run would ever reclaim anything.
            logger.LogError(
                exception,
                "The proof asset sweep failed and deleted nothing; the next run retries.");
        }
    }
}
