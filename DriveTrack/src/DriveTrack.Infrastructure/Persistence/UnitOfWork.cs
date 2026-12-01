using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Infrastructure.Identity;
using DriveTrack.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DriveTrack.Infrastructure.Persistence;

public sealed class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly ScopedIdentity _identity;
    private bool _committed;

    internal UnitOfWork(AppDbContext context, IDbContextTransaction transaction, ScopedIdentity identity)
    {
        _context = context;
        _transaction = transaction;
        _identity = identity;

        Users = new EfUserAccountRepository(context, identity);
        Clients = new EfClientRepository(context);
        Drivers = new EfDriverRepository(context);
        Vehicles = new EfVehicleRepository(context);
        Deliveries = new EfDeliveryRepository(context);
        Shifts = new EfShiftRepository(context);
        Reviews = new EfReviewRepository(context);
        ProofOfDeliveries = new EfProofOfDeliveryRepository(context);
        NotificationAttempts = new EfNotificationAttemptRepository(context);
        TimelineEntries = new EfTimelineEntryRepository(context);
        Messages = new EfMessageRepository(context);
    }

    public IUserAccountRepository Users { get; }

    public IClientRepository Clients { get; }

    public IDriverRepository Drivers { get; }

    public IVehicleRepository Vehicles { get; }

    public IDeliveryRepository Deliveries { get; }

    public IShiftRepository Shifts { get; }

    public IReviewRepository Reviews { get; }

    public IProofOfDeliveryRepository ProofOfDeliveries { get; }

    public INotificationAttemptRepository NotificationAttempts { get; }

    public ITimelineEntryRepository TimelineEntries { get; }

    public IMessageRepository Messages { get; }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_committed)
        {
            throw new InvalidOperationException(
                "This unit of work has already been committed. Each operation gets one "
                + "scope and one commit; create a new scope for the next operation.");
        }

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            await _transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // Must precede the DbUpdateException arm (its base type). A lost update - two admins, or a delivery's
            // xmin token on a double-submit - is a 409 conflict, not a 500.
            throw new ConflictException(
                ErrorCode.COMMON_CONFLICT,
                "The row was changed or removed by another caller since it was read.",
                exception);
        }
        catch (DbUpdateException exception)
        {
            // EfUserAccountRepository.FlushAsync is the only other caller of the translator.
            var translated = PostgresConstraintTranslator.Translate(exception);

            if (ReferenceEquals(translated, exception))
            {
                // Rethrow in place to keep the original stack trace.
                throw;
            }

            throw translated;
        }

        _committed = true;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _transaction.DisposeAsync();
        }
        finally
        {
            try
            {
                // Before the context: a manager's store must not outlive the pooled context.
                _identity.Dispose();
            }
            finally
            {
                // In a finally so a throwing rollback cannot leak a pooled context.
                await _context.DisposeAsync();
            }
        }
    }
}
