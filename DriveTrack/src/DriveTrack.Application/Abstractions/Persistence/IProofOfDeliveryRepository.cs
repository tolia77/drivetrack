using DriveTrack.Application.Authorization;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Abstractions.Persistence;

/// <summary>No Update: a proof is immutable. Remove is only for a capture whose evidence failed to store.</summary>
public interface IProofOfDeliveryRepository
{
    Task<ProofOfDelivery?> GetByIdAsync(int id, CancellationToken cancellationToken);

    Task<bool> ExistsForDeliveryAsync(int deliveryId, CancellationToken cancellationToken);

    Task<int> CountForDeliveriesAsync(
        IReadOnlyCollection<int> deliveryIds,
        CancellationToken cancellationToken);

    Task<ProofOfDelivery?> FindVisibleByDeliveryAsync(
        int deliveryId,
        AccessScope scope,
        CancellationToken cancellationToken);

    Task<ProofAsset?> FindVisibleAssetAsync(
        int assetId,
        AccessScope scope,
        CancellationToken cancellationToken);

    void Add(ProofOfDelivery proof);

    void Remove(ProofOfDelivery proof);
}
