using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Infrastructure.Objects;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DriveTrack.Integration.Tests.Deliveries;

// Real PostgreSQL for the "does a row name it" read; the fake store for ages and deletes.
public class ProofAssetSweepTests(PostgresFixture postgres)
{
    private static readonly TimeSpan Grace = TimeSpan.FromHours(1);

    private static readonly DateTimeOffset Old = Seed.Instant - TimeSpan.FromHours(2);

    private static readonly DateTimeOffset Young = Seed.Instant - TimeSpan.FromMinutes(10);

    [Fact]
    public async Task Only_an_old_proof_object_no_row_names_is_deleted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (store, sweeper) = Arrange(database.UnitOfWorkFactory);

        await ProofNamingAsync(database, cancellationToken, "proof/referenced");

        store.Put("proof/referenced", Old);
        store.Put("proof/orphan-old", Old);
        store.Put("proof/orphan-young", Young);
        store.Put("other/foreign", Old);

        var result = await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Equal(["proof/orphan-old"], store.Deleted);
        Assert.Equal(["other/foreign", "proof/orphan-young", "proof/referenced"], store.Keys);

        // The foreign key is never even listed: the sweep asks for proof/ only.
        Assert.Equal(3, result.Listed);
        Assert.Equal(2, result.Kept);
        Assert.Equal(1, result.Deleted);
        Assert.Empty(result.Failures);
    }

    [Fact]
    public async Task A_foreign_key_the_store_lists_anyway_is_kept()
    {
        // The store's prefix filter is not the safety rule; the sweeper's own check is.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (store, sweeper) = Arrange(database.UnitOfWorkFactory);

        store.IgnoresPrefix = true;
        store.Put("other/x", Old);
        store.Put("proof/orphan-old", Old);

        var result = await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Equal(["proof/orphan-old"], store.Deleted);
        Assert.Equal(["other/x"], store.Keys);
        Assert.Equal(2, result.Listed);
        Assert.Equal(1, result.Kept);
    }

    [Fact]
    public async Task A_young_orphan_is_kept_until_a_later_run_finds_it_past_the_grace()
    {
        // The grace absorbs a listing that races a capture's own clean-up; it must delay, not exempt.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var clock = new FixedTimeProvider(Seed.Instant);
        var (store, sweeper) = Arrange(database.UnitOfWorkFactory, clock);

        store.Put("proof/orphan-young", Young);

        var first = await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Equal(0, first.Deleted);
        Assert.Empty(store.Deleted);

        clock.Now += Grace;

        var second = await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Equal(1, second.Deleted);
        Assert.Equal(["proof/orphan-young"], store.Deleted);
    }

    [Fact]
    public async Task An_object_exactly_as_old_as_the_grace_is_kept()
    {
        // "Older than the grace" is strict; the boundary is where an off-by-one would delete live evidence.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (store, sweeper) = Arrange(database.UnitOfWorkFactory);

        store.Put("proof/on-the-boundary", Seed.Instant - Grace);

        await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Empty(store.Deleted);
    }

    [Fact]
    public async Task The_objects_of_a_deleted_delivery_are_deleted_on_the_next_run()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (store, sweeper) = Arrange(database.UnitOfWorkFactory);

        var deliveryId = await ProofNamingAsync(
            database, cancellationToken, "proof/signature", "proof/photo");

        store.Put("proof/signature", Old);
        store.Put("proof/photo", Old);

        // Proves the rows protect the objects before the delete, so the next assertion is not vacuous.
        Assert.Equal(0, (await sweeper.SweepAsync(Grace, cancellationToken)).Deleted);

        // Raw SQL, as the delivery delete leaves it: the cascade removes rows, never objects.
        await database.ExecuteAsync($"DELETE FROM deliveries WHERE id = {deliveryId}", cancellationToken);

        var result = await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Equal(2, result.Deleted);
        Assert.Equal(["proof/photo", "proof/signature"], store.Deleted.Order(StringComparer.Ordinal));
        Assert.Empty(store.Keys);
    }

    [Fact]
    public async Task A_database_that_cannot_be_read_deletes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // A database that does not exist fails exactly where a down one would: opening the unit of work.
        var unreachable = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = "drivetrack_absent_" + Guid.NewGuid().ToString("N")[..12],
        }.ConnectionString;

        await using var services = TestDatabase.BuildProvider(unreachable);

        var (store, sweeper) = Arrange(services.GetRequiredService<IUnitOfWorkFactory>());

        store.Put("proof/orphan-old", Old);

        await Assert.ThrowsAnyAsync<Exception>(() => sweeper.SweepAsync(Grace, cancellationToken));

        Assert.Empty(store.Deleted);
        Assert.Equal(["proof/orphan-old"], store.Keys);
    }

    [Fact]
    public async Task A_listing_that_fails_deletes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (store, sweeper) = Arrange(database.UnitOfWorkFactory);

        store.Put("proof/orphan-old", Old);
        store.ListingFailure = new HttpRequestException("The node did not answer.");

        await Assert.ThrowsAsync<HttpRequestException>(() => sweeper.SweepAsync(Grace, cancellationToken));

        Assert.Empty(store.Deleted);
    }

    [Fact]
    public async Task A_refused_delete_is_reported_and_the_others_still_go()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (store, sweeper) = Arrange(database.UnitOfWorkFactory);

        store.Put("proof/a", Old);
        store.Put("proof/b", Old);
        store.Put("proof/c", Old);
        store.DeleteRefusedFor = key => key == "proof/b";

        var result = await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Equal(["proof/a", "proof/c"], store.Deleted);
        Assert.Equal("proof/b", Assert.Single(result.Failures).Key);
        Assert.Equal(3, result.Listed);
        Assert.Equal(2, result.Deleted);
        Assert.Equal(0, result.Kept);
    }

    [Fact]
    public async Task A_referenced_key_past_the_first_batch_is_still_kept()
    {
        // More candidates than one batch, with the protected key in the second: a sweep that read only
        // the first batch would delete it.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var (store, sweeper) = Arrange(database.UnitOfWorkFactory);

        const int orphans = 1500;

        for (var index = 0; index < orphans; index++)
        {
            store.Put($"proof/{index:D5}", Old);
        }

        // Sorts after every orphan, so it lands in the last batch.
        await ProofNamingAsync(database, cancellationToken, "proof/zz-referenced");
        store.Put("proof/zz-referenced", Old);

        var result = await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Equal(orphans, result.Deleted);
        Assert.Equal(["proof/zz-referenced"], store.Keys);
    }

    [Fact]
    public async Task No_unit_of_work_is_open_while_the_store_is_called()
    {
        // AD-5: a store call can stall for seconds, and a scope held across it pins a pooled connection.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(postgres.ConnectionString, cancellationToken);

        var scopes = new CountingUnitOfWorkFactory(database.UnitOfWorkFactory);
        var store = new FakeAssetStore();
        var watched = new ScopeCheckingStore(store, scopes);
        var sweeper = IProofAssetSweeper.Create(scopes, watched, new FixedTimeProvider(Seed.Instant));

        await ProofNamingAsync(database, cancellationToken, "proof/referenced");

        store.Put("proof/referenced", Old);
        store.Put("proof/orphan", Old);

        await sweeper.SweepAsync(Grace, cancellationToken);

        Assert.Equal(1, scopes.Created);
        Assert.Equal(["proof/orphan"], store.Deleted);
        Assert.True(watched.Calls >= 2, "The store was not called for both the listing and the delete.");
        Assert.Empty(watched.CallsWithAScopeOpen);
    }

    [Fact]
    public async Task A_failed_run_is_logged_and_the_worker_runs_again()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var sweeper = new ScriptedSweeper(
            _ => throw new NpgsqlException("The database is down."),
            _ => new ProofAssetSweepResult(
                4,
                2,
                1,
                [new ProofAssetDeleteFailure("proof/refused", new InvalidOperationException("No."))]));

        var logs = new RecordingLogger();

        using (var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs)))
        using (var worker = new ProofAssetSweepWorker(
                   sweeper,
                   Options.Create(new ProofAssetSweepOptions
                   {
                       Grace = Grace,
                       FirstRunDelay = TimeSpan.Zero,
                       Interval = TimeSpan.FromMilliseconds(10),
                   }),
                   TimeProvider.System,
                   loggers.CreateLogger<ProofAssetSweepWorker>()))
        {
            await worker.StartAsync(cancellationToken);

            await sweeper.Finished.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);

            await worker.StopAsync(cancellationToken);
        }

        Assert.All(sweeper.Graces, grace => Assert.Equal(Grace, grace));

        const string category = nameof(ProofAssetSweepWorker);

        Assert.Contains("failed", Assert.Single(logs.Messages(LogLevel.Error, category)), StringComparison.Ordinal);
        Assert.Contains("proof/refused", Assert.Single(logs.Messages(LogLevel.Warning, category)), StringComparison.Ordinal);

        // Filtered: the worker may already have run once more, unscripted, before it stopped.
        var counts = Assert.Single(
            logs.Messages(LogLevel.Information, category),
            message => message.Contains("listed 4", StringComparison.Ordinal));

        Assert.Contains("kept 2", counts, StringComparison.Ordinal);
        Assert.Contains("deleted 1", counts, StringComparison.Ordinal);
    }

    private static (FakeAssetStore Store, IProofAssetSweeper Sweeper) Arrange(
        IUnitOfWorkFactory unitOfWorkFactory,
        TimeProvider? clock = null)
    {
        clock ??= new FixedTimeProvider(Seed.Instant);

        var store = new FakeAssetStore { Clock = clock };

        return (store, IProofAssetSweeper.Create(unitOfWorkFactory, store, clock));
    }

    private static async Task<int> ProofNamingAsync(
        TestDatabase database,
        CancellationToken cancellationToken,
        params string[] keys)
    {
        await using var context = await database.CreateContextAsync(cancellationToken);

        var delivery = await Seed.DeliveryAsync(context, cancellationToken);

        var proof = new ProofOfDelivery
        {
            DeliveryId = delivery.Id,
            RecipientName = "Recipient",
            CaptureLocation = Seed.Location(),
            CapturedAt = Seed.Instant,
        };

        foreach (var key in keys)
        {
            proof.Assets.Add(new ProofAsset
            {
                Kind = ProofAssetKind.Photo,
                StorageKey = key,
                ContentType = "image/png",
            });
        }

        context.ProofOfDeliveries.Add(proof);
        await context.SaveChangesAsync(cancellationToken);

        return delivery.Id;
    }

    private sealed class CountingUnitOfWorkFactory(IUnitOfWorkFactory inner) : IUnitOfWorkFactory
    {
        private int _open;
        private int _created;

        public int Open => Volatile.Read(ref _open);

        public int Created => Volatile.Read(ref _created);

        public async Task<IUnitOfWork> CreateAsync(CancellationToken cancellationToken)
        {
            var unitOfWork = await inner.CreateAsync(cancellationToken);

            Interlocked.Increment(ref _open);
            Interlocked.Increment(ref _created);

            return new Counted(unitOfWork, this);
        }

        private sealed class Counted(IUnitOfWork inner, CountingUnitOfWorkFactory owner) : IUnitOfWork
        {
            public IUserAccountRepository Users => inner.Users;

            public IClientRepository Clients => inner.Clients;

            public IDriverRepository Drivers => inner.Drivers;

            public IVehicleRepository Vehicles => inner.Vehicles;

            public IDeliveryRepository Deliveries => inner.Deliveries;

            public IShiftRepository Shifts => inner.Shifts;

            public IReviewRepository Reviews => inner.Reviews;

            public IProofOfDeliveryRepository ProofOfDeliveries => inner.ProofOfDeliveries;

            public INotificationAttemptRepository NotificationAttempts => inner.NotificationAttempts;

            public ITimelineEntryRepository TimelineEntries => inner.TimelineEntries;

            public IMessageRepository Messages => inner.Messages;

            public Task CommitAsync(CancellationToken cancellationToken) => inner.CommitAsync(cancellationToken);

            public async ValueTask DisposeAsync()
            {
                await inner.DisposeAsync();

                Interlocked.Decrement(ref owner._open);
            }
        }
    }

    // Records every store call made while a unit of work was open.
    private sealed class ScopeCheckingStore(FakeAssetStore inner, CountingUnitOfWorkFactory scopes) : IAssetStore
    {
        private readonly Lock _gate = new();
        private readonly List<string> _offending = [];
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public IReadOnlyList<string> CallsWithAScopeOpen
        {
            get
            {
                lock (_gate)
                {
                    return [.. _offending];
                }
            }
        }

        public string NewKey(string contentType) => inner.NewKey(contentType);

        public Task SaveAsync(
            string key,
            Stream content,
            string contentType,
            CancellationToken cancellationToken)
        {
            Check(nameof(SaveAsync));

            return inner.SaveAsync(key, content, contentType, cancellationToken);
        }

        public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
        {
            Check(nameof(OpenAsync));

            return inner.OpenAsync(key, cancellationToken);
        }

        public async IAsyncEnumerable<StoredObject> ListAsync(
            string prefix,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await foreach (var stored in inner.ListAsync(prefix, cancellationToken))
            {
                // Per page item: the scope must stay closed for the whole listing, not just its start.
                Check(nameof(ListAsync));

                yield return stored;
            }
        }

        public Task DeleteAsync(string key, CancellationToken cancellationToken)
        {
            Check(nameof(DeleteAsync));

            return inner.DeleteAsync(key, cancellationToken);
        }

        private void Check(string call)
        {
            Interlocked.Increment(ref _calls);

            if (scopes.Open > 0)
            {
                lock (_gate)
                {
                    _offending.Add(call);
                }
            }
        }
    }

    private sealed class ScriptedSweeper(params Func<TimeSpan, ProofAssetSweepResult>[] runs) : IProofAssetSweeper
    {
        private readonly Lock _gate = new();
        private readonly List<TimeSpan> _graces = [];
        private int _next;

        public TaskCompletionSource Finished { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<TimeSpan> Graces
        {
            get
            {
                lock (_gate)
                {
                    return [.. _graces];
                }
            }
        }

        public Task<ProofAssetSweepResult> SweepAsync(TimeSpan grace, CancellationToken cancellationToken)
        {
            int index;

            lock (_gate)
            {
                _graces.Add(grace);
                index = _next++;
            }

            // Runs past the script repeat nothing, so the log assertions count only the scripted ones.
            if (index >= runs.Length)
            {
                Finished.TrySetResult();

                return Task.FromResult(new ProofAssetSweepResult(0, 0, 0, []));
            }

            try
            {
                return Task.FromResult(runs[index](grace));
            }
            finally
            {
                if (index == runs.Length - 1)
                {
                    Finished.TrySetResult();
                }
            }
        }
    }
}
