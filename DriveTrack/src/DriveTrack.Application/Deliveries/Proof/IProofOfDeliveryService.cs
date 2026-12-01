namespace DriveTrack.Application.Deliveries.Proof;

public interface IProofOfDeliveryService
{
    Task<ProofOfDeliveryView> CaptureAsync(
        int deliveryId,
        CaptureProofCommand command,
        CancellationToken cancellationToken);

    Task<ProofOfDeliveryView> GetAsync(int deliveryId, CancellationToken cancellationToken);

    Task<ProofAssetContent> OpenAssetAsync(int assetId, CancellationToken cancellationToken);
}
