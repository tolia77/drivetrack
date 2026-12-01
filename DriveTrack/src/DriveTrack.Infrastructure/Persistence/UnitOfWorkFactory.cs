using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence;

/// <summary>Singleton-safe: holds no context; each scope gets a fresh pooled one.</summary>
public sealed class UnitOfWorkFactory(
    IDbContextFactory<AppDbContext> contextFactory,
    ScopedIdentityFactory identityFactory)
    : IUnitOfWorkFactory
{
    public async Task<IUnitOfWork> CreateAsync(CancellationToken cancellationToken)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        try
        {
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var identity = identityFactory.Create(context);

            return new UnitOfWork(context, transaction, identity);
        }
        catch
        {
            // The caller never gets the scope, so return the context to the pool here or it drains.
            await context.DisposeAsync();
            throw;
        }
    }
}
