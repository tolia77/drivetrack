using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;

namespace DriveTrack.Application.Deliveries.Proof;

// CapturedByName is null (withheld) for every role but administrator and dispatcher.
public sealed record ProofOfDeliveryView(
    int DeliveryId,
    string RecipientName,
    LocationView CaptureLocation,
    DateTimeOffset CapturedAt,
    string? CapturedByName,
    IReadOnlyList<ProofAssetView> Assets);
