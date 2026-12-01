using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Common;

namespace DriveTrack.Domain.Deliveries;

public sealed class ProofOfDelivery
{
    public int Id { get; set; }

    public int DeliveryId { get; set; }

    public required string RecipientName { get; set; }

    public required Location CaptureLocation { get; set; }

    public DateTimeOffset CapturedAt { get; set; }

    public UserId? CapturedByUserId { get; set; }

    public ICollection<ProofAsset> Assets { get; } = [];
}
