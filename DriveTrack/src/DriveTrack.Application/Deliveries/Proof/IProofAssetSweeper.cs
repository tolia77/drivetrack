using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;

namespace DriveTrack.Application.Deliveries.Proof;

/// <summary>A system job, not a user capability: nothing a user can reach calls it.</summary>
public interface IProofAssetSweeper
{
    /// <summary>
    /// One run. Throws, having deleted nothing, if the store cannot be listed or the database cannot be
    /// read; a failed single delete is reported in the result instead.
    /// </summary>
    Task<ProofAssetSweepResult> SweepAsync(TimeSpan grace, CancellationToken cancellationToken);

    /// <summary>The only way to build one: the implementation is internal (see ProofAssetSweeper).</summary>
    static IProofAssetSweeper Create(
        IUnitOfWorkFactory unitOfWorkFactory,
        IAssetStore assetStore,
        TimeProvider timeProvider) =>
        new ProofAssetSweeper(unitOfWorkFactory, assetStore, timeProvider);
}
