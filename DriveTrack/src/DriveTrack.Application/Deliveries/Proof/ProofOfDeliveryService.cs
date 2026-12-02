using System.Globalization;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using FluentValidation;

namespace DriveTrack.Application.Deliveries.Proof;

// Every public method calls IAccessGuard inline: the guard coverage gate inspects each method's own IL.
// Capture order: read, authorize and validate in a scope that never commits; mint keys; commit the row;
// then write the bytes with no scope open. Writing first would orphan objects that only the background
// sweep reclaims, hours later. If a write fails, the proof is removed again so the driver can capture
// again; whatever bytes did land are left for that sweep.
public sealed class ProofOfDeliveryService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IAssetStore assetStore,
    IValidator<CaptureProofCommand> captureValidator) : IProofOfDeliveryService
{
    public async Task<ProofOfDeliveryView> CaptureAsync(
        int deliveryId,
        CaptureProofCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // An explicit block: this scope must end before the store write below.
        await using (var reading = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            var delivery = await reading.Deliveries.GetByIdAsync(deliveryId, cancellationToken);

            // Run on a possibly-null row so a caller who may not act is refused before learning the delivery exists.
            accessGuard.RequireAssignedDriver(delivery?.DriverId);

            if (delivery is null)
            {
                throw NotFound(deliveryId);
            }

            await captureValidator.EnsureValidAsync(command, cancellationToken);

            // Asked again inside the writing transaction, because two racing captures would both pass this check.
            if (await reading.ProofOfDeliveries.ExistsForDeliveryAsync(deliveryId, cancellationToken))
            {
                throw AlreadyCaptured(deliveryId);
            }
        }

        // Minting a key creates nothing, so every refusal below still leaves the bucket untouched.
        var pending = new List<PendingAsset>(command.Assets!.Count);

        foreach (var upload in command.Assets)
        {
            // MIME types are case-insensitive; normalise once so the row, the view and the header share one spelling.
            var contentType = upload.ContentType!.Trim().ToLowerInvariant();

            pending.Add(new PendingAsset(
                upload.Kind,
                contentType,
                assetStore.NewKey(contentType),
                upload.Content));
        }

        // A block so no unit of work (or pooled connection) is held while the bytes upload.
        ProofOfDelivery proof;
        string? capturedBy;

        await using (var writing = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            // Re-checked in the transaction; the unique index on delivery_id is the final backstop for a race.
            if (await writing.ProofOfDeliveries.ExistsForDeliveryAsync(deliveryId, cancellationToken))
            {
                throw AlreadyCaptured(deliveryId);
            }

            proof = new ProofOfDelivery
            {
                DeliveryId = deliveryId,
                RecipientName = command.RecipientName!.Trim(),

                CaptureLocation = new Location(
                    command.CaptureLocation!.Latitude!.Value,
                    command.CaptureLocation.Longitude!.Value,
                    Address: null,
                    AddressResolvedAt: null),

                // Never caller-supplied: evidence must not carry an instant the caller chose.
                CapturedAt = timeProvider.GetUtcNow(),
                CapturedByUserId = currentUser.UserId,
            };

            foreach (var asset in pending)
            {
                proof.Assets.Add(new ProofAsset
                {
                    Kind = asset.Kind,
                    StorageKey = asset.Key,
                    ContentType = asset.ContentType,
                });
            }

            writing.ProofOfDeliveries.Add(proof);

            // Read before the commit, while the scope is still open.
            capturedBy = await CapturerNameAsync(writing, currentUser.UserId, cancellationToken);

            await writing.CommitAsync(cancellationToken);
        }

        // CancellationToken.None: the row is already committed, so cancelling now would leave a proof whose
        // evidence was never written. A failure removes the proof (RemoveUnstoredAsync) and propagates.
        try
        {
            foreach (var asset in pending)
            {
                await assetStore.SaveAsync(asset.Key, asset.Content, asset.ContentType, CancellationToken.None);
            }
        }
        catch (Exception failure)
        {
            await RemoveUnstoredAsync(proof.Id, failure);
            throw;
        }

        return View(proof, capturedBy);
    }

    // Takes back a proof whose evidence did not reach the store. CancellationToken.None for the same reason
    // as the upload; if the removal fails too, both failures are reported.
    private async Task RemoveUnstoredAsync(int proofId, Exception failure)
    {
        try
        {
            await using var cleanup = await unitOfWorkFactory.CreateAsync(CancellationToken.None);

            if (await cleanup.ProofOfDeliveries.GetByIdAsync(proofId, CancellationToken.None) is { } stale)
            {
                cleanup.ProofOfDeliveries.Remove(stale);
                await cleanup.CommitAsync(CancellationToken.None);
            }
        }
        catch (Exception removal)
        {
            throw new AggregateException(
                "A proof whose evidence was not stored could not be removed again.",
                failure,
                removal);
        }
    }

    public async Task<ProofOfDeliveryView> GetAsync(int deliveryId, CancellationToken cancellationToken)
    {
        var scope = accessGuard.RequireScope();

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var proof = await unitOfWork.ProofOfDeliveries.FindVisibleByDeliveryAsync(
                        deliveryId,
                        scope,
                        cancellationToken)
                    ?? throw NotFound(deliveryId);

        return View(proof, await CapturerNameAsync(unitOfWork, proof.CapturedByUserId, cancellationToken));
    }

    public async Task<ProofAssetContent> OpenAssetAsync(int assetId, CancellationToken cancellationToken)
    {
        var scope = accessGuard.RequireScope();

        string key;
        string contentType;

        // A block so the transaction closes before the store read.
        await using (var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            var asset = await unitOfWork.ProofOfDeliveries.FindVisibleAssetAsync(
                            assetId,
                            scope,
                            cancellationToken)
                        ?? throw NoSuchAsset(assetId);

            key = asset.StorageKey;
            contentType = asset.ContentType;
        }

        // A missing object is a 404, not a 500: the bucket can be emptied out of band.
        var content = await assetStore.OpenAsync(key, cancellationToken)
                      ?? throw NoSuchAsset(assetId);

        return new ProofAssetContent(contentType, content);
    }

    private sealed record PendingAsset(
        ProofAssetKind Kind,
        string ContentType,
        string Key,
        Stream Content);

    // The disclosure decision: only dispatch learns who captured the proof.
    private async Task<string?> CapturerNameAsync(
        IUnitOfWork unitOfWork,
        UserId? capturedByUserId,
        CancellationToken cancellationToken)
    {
        if (currentUser.Role is not (UserRole.Admin or UserRole.Dispatcher))
        {
            return null;
        }

        if (capturedByUserId is not { } userId)
        {
            return null;
        }

        var account = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);

        return account?.DisplayName;
    }

    private static ProofOfDeliveryView View(ProofOfDelivery proof, string? capturedByName) =>
        new(
            proof.DeliveryId,
            proof.RecipientName,
            new LocationView(
                new MapLocation(proof.CaptureLocation.Latitude, proof.CaptureLocation.Longitude),
                proof.CaptureLocation.Address),
            proof.CapturedAt,
            capturedByName,

            // An Include promises no order: signature first, then photographs by id.
            [.. proof.Assets
                .OrderBy(asset => asset.Kind == ProofAssetKind.Signature ? 0 : 1)
                .ThenBy(asset => asset.Id)
                .Select(asset => new ProofAssetView(asset.Id, asset.Kind, asset.ContentType))]);

    // One answer for "no such delivery", "not yours" and "no proof yet", so existence is not disclosed.
    private static NotFoundException NotFound(int deliveryId) =>
        new(
            ErrorCode.COMMON_NOT_FOUND,
            "No proof of delivery is readable for delivery "
                + deliveryId.ToString(CultureInfo.InvariantCulture) + ".");

    private static NotFoundException NoSuchAsset(int assetId) =>
        new(
            ErrorCode.COMMON_NOT_FOUND,
            "No proof asset is readable with id "
                + assetId.ToString(CultureInfo.InvariantCulture) + ".");

    private static ConflictException AlreadyCaptured(int deliveryId) =>
        new(
            ErrorCode.DELIVERY_PROOF_ALREADY_CAPTURED,
            "Delivery " + deliveryId.ToString(CultureInfo.InvariantCulture)
                + " already has a proof of delivery, and a proof is never replaced.");
}
