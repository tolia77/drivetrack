namespace DriveTrack.Application.Abstractions.Persistence;

/// <summary>
/// One short-lived context and transaction per operation; disposing without committing rolls back.
/// Never inject a context directly: a scoped context on a Blazor Server circuit lives for hours.
/// </summary>
public interface IUnitOfWork : IAsyncDisposable
{
    IUserAccountRepository Users { get; }

    IClientRepository Clients { get; }

    IDriverRepository Drivers { get; }

    IVehicleRepository Vehicles { get; }

    IDeliveryRepository Deliveries { get; }

    IShiftRepository Shifts { get; }

    IReviewRepository Reviews { get; }

    IProofOfDeliveryRepository ProofOfDeliveries { get; }

    INotificationAttemptRepository NotificationAttempts { get; }

    ITimelineEntryRepository TimelineEntries { get; }

    IMessageRepository Messages { get; }

    /// <summary>Saves and commits. Call once per scope.</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}
