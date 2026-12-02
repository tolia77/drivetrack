using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfProofOfDeliveryRepository(AppDbContext context) : IProofOfDeliveryRepository
{
    public Task<ProofOfDelivery?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        context.ProofOfDeliveries.FirstOrDefaultAsync(proof => proof.Id == id, cancellationToken);

    public Task<bool> ExistsForDeliveryAsync(int deliveryId, CancellationToken cancellationToken) =>
        context.ProofOfDeliveries
            .AsNoTracking()
            .AnyAsync(proof => proof.DeliveryId == deliveryId, cancellationToken);

    public Task<int> CountForDeliveriesAsync(
        IReadOnlyCollection<int> deliveryIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(deliveryIds);

        if (deliveryIds.Count == 0)
        {
            // PostgreSQL cannot run an empty IN () clause.
            return Task.FromResult(0);
        }

        var keys = deliveryIds.Distinct().ToArray();

        return context.ProofOfDeliveries
            .AsNoTracking()
            .CountAsync(proof => keys.Contains(proof.DeliveryId), cancellationToken);
    }

    public Task<ProofOfDelivery?> FindVisibleByDeliveryAsync(
        int deliveryId,
        AccessScope scope,
        CancellationToken cancellationToken)
    {
        // Composed outside the lambda so the translator sees a subquery rather than a method call.
        var visible = Visible(scope);

        return context.ProofOfDeliveries
            .AsNoTracking()
            .Include(proof => proof.Assets)
            .Where(proof => proof.DeliveryId == deliveryId)
            .Where(proof => visible.Any(delivery => delivery.Id == proof.DeliveryId))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<ProofAsset?> FindVisibleAssetAsync(
        int assetId,
        AccessScope scope,
        CancellationToken cancellationToken)
    {
        var visible = Visible(scope);

        // ProofAsset has no DbSet of its own, so the set is asked for by type.
        return context.Set<ProofAsset>()
            .AsNoTracking()
            .Where(asset => asset.Id == assetId)
            .Where(asset => context.ProofOfDeliveries.Any(proof =>
                proof.Id == asset.ProofOfDeliveryId
                && visible.Any(delivery => delivery.Id == proof.DeliveryId)))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlySet<string>> FindReferencedKeysAsync(
        IReadOnlyCollection<string> storageKeys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storageKeys);

        if (storageKeys.Count == 0)
        {
            // PostgreSQL cannot run an empty IN () clause.
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var keys = storageKeys.Distinct(StringComparer.Ordinal).ToArray();

        // Sent as one array parameter (= ANY): storage_key has no index, so callers keep batches small.
        var referenced = await context.Set<ProofAsset>()
            .AsNoTracking()
            .Where(asset => keys.Contains(asset.StorageKey))
            .Select(asset => asset.StorageKey)
            .Distinct()
            .ToListAsync(cancellationToken);

        return referenced.ToHashSet(StringComparer.Ordinal);
    }

    public void Add(ProofOfDelivery proof) => context.ProofOfDeliveries.Add(proof);

    public void Remove(ProofOfDelivery proof) => context.ProofOfDeliveries.Remove(proof);

    private IQueryable<Delivery> Visible(AccessScope scope)
    {
        var rows = context.Deliveries.AsNoTracking();

        if (scope.DriverId is { } driverId)
        {
            rows = rows.Where(delivery => delivery.DriverId == driverId);
        }

        if (scope.ClientId is { } clientId)
        {
            rows = rows.Where(delivery => delivery.ClientId == clientId);
        }

        return rows;
    }
}
