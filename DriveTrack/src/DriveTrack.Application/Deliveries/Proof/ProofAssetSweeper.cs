using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;

namespace DriveTrack.Application.Deliveries.Proof;

// Reclaims proof objects no proof_assets row names: those of deleted deliveries (the cascade removes rows
// only) and those of a capture whose upload failed and was taken back. Named not *Service: it is a
// system job with no caller to guard, like DeliverySideEffectRunner.
//
// Three phases, in this order, so a run that cannot list or cannot read deletes nothing, the read is made
// after the listing, and no unit of work is open across a store call (AD-5):
// list every candidate; read which of them rows name, in one short unit of work; delete the rest.
//
// Internal, built through IProofAssetSweeper.Create: no adapter can name it, so like the side-effect
// runner it needs no guard, and unlike a public class it needs no blind-spot entry in GuardCoverageTests.
internal sealed class ProofAssetSweeper(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAssetStore assetStore,
    TimeProvider timeProvider) : IProofAssetSweeper
{
    public const string Prefix = "proof/";

    // storage_key has no index; small = ANY(...) batches keep each lookup cheap.
    internal const int BatchSize = 1000;

    public async Task<ProofAssetSweepResult> SweepAsync(TimeSpan grace, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(grace, TimeSpan.Zero);

        // Taken before the listing, so an object written while the run is listing is always young.
        var cutoff = timeProvider.GetUtcNow() - grace;

        var listed = 0;
        var candidates = new List<string>();

        await foreach (var stored in assetStore.ListAsync(Prefix, cancellationToken))
        {
            listed++;

            // The prefix is checked again here: the store's filter is not this job's safety rule.
            if (stored.Key.StartsWith(Prefix, StringComparison.Ordinal) && stored.LastModified < cutoff)
            {
                candidates.Add(stored.Key);
            }
        }

        var referenced = new HashSet<string>(StringComparer.Ordinal);

        if (candidates.Count > 0)
        {
            // Read only, so disposing without a commit is the intended end.
            await using var reading = await unitOfWorkFactory.CreateAsync(cancellationToken);

            foreach (var batch in candidates.Chunk(BatchSize))
            {
                referenced.UnionWith(
                    await reading.ProofOfDeliveries.FindReferencedKeysAsync(batch, cancellationToken));
            }
        }

        var deleted = 0;
        var failures = new List<ProofAssetDeleteFailure>();

        foreach (var key in candidates)
        {
            if (referenced.Contains(key))
            {
                continue;
            }

            try
            {
                await assetStore.DeleteAsync(key, cancellationToken);
                deleted++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // One refused delete must not strand the rest; the next run retries it.
                failures.Add(new ProofAssetDeleteFailure(key, exception));
            }
        }

        return new ProofAssetSweepResult(listed, listed - deleted - failures.Count, deleted, failures);
    }
}
