using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Entities;
using Laveyana.Maui.UI.State.Persistence;
using Laveyana.Maui.UI.State.Transactions;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class AutomaticPersistenceTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    [Test]
    public void CleanWeakEntityIsPinnedByPersistentCommitBeforeUserNotifications()
    {
        var store = CreateStore();
        try
        {
            var model = store.Register(new PersistedTrack { Id = 1 }, isDirty: false);
            Assert.That(store.StrongCount, Is.Zero);
            model.Progress = 7;
            Assert.That(store.TrackedDirtyCount, Is.Zero);
            using var observer = ((IObservableState)model).Subscribe(change =>
            {
                Assert.That(store.TryGetDirtyTicket(1, out _), Is.True);
                throw new InvalidOperationException("User observer failed.");
            });
            Assert.Throws<AggregateException>(() => model.Title = "changed");
            Assert.That(store.StrongCount, Is.EqualTo(1));
            Assert.That(store.TrackedDirtyCount, Is.EqualTo(1));
            Assert.That(store.TryEvict(1), Is.False);
            Assert.That(store.TryGetDirtyTicket(1, out long ticket), Is.True);
            Assert.That(store.MarkSaved(1, ticket), Is.True);
            Assert.That(store.StrongCount, Is.Zero);
        }
        finally { store.DisposeAsync().AsTask().WaitAsync(Deadline).GetAwaiter().GetResult(); }
    }

    [Test]
    public void NoOpBatchAndRolledBackTransactionDoNotMarkDirty()
    {
        var store = CreateStore();
        try
        {
            var model = store.Register(new PersistedTrack { Id = 1 }, isDirty: false);
            using (((IObservableState)model).BeginUpdate())
            {
                model.Title = "temporary";
                model.Title = "initial";
            }
            Assert.That(store.TrackedDirtyCount, Is.Zero);
            using var transaction = new UiRamContext().BeginTransaction();
            var failed = transaction.Set(model, PersistedTrack.ObservableKeys.Title, "rejected")
                .Validate(() => false, "reject").Commit();
            Assert.That(failed.Status, Is.EqualTo(UiResultStatus.Failed));
            Assert.That(store.TrackedDirtyCount, Is.Zero);
            using var accepted = new UiRamContext().BeginTransaction();
            Assert.That(accepted.Set(model, PersistedTrack.ObservableKeys.Title, "accepted").Commit().Status,
                Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(store.TrackedDirtyCount, Is.EqualTo(1));
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            Assert.That(store.TryGetDirtyTicket(1, out long ticket), Is.True);
            Assert.That(store.MarkSaved(1, ticket), Is.True);
        }
        finally { store.DisposeAsync().AsTask().WaitAsync(Deadline).GetAwaiter().GetResult(); }
    }

    [Test]
    public void BoundedQueueAutomaticallyDrainsAllDirtyEntitiesAndCoalescesLatestRevision()
    {
        var store = CreateStore();
        try
        {
            var provider = new Provider();
            var saver = CreateSaver(store, provider);
            var one = store.Register(new PersistedTrack { Id = 1 });
            var two = store.Register(new PersistedTrack { Id = 2 });
            one.Title = "old";
            one.Title = "latest";
            two.Title = "second";
            Assert.That(store.TrackedDirtyCount, Is.EqualTo(2));
            Assert.That(saver.IsFlushDue, Is.True);
            Assert.That(saver.PendingCount, Is.Zero);
            for (int i = 0; i < 2; i++)
                Assert.That(saver.FlushAsync().WaitAsync(Deadline).GetAwaiter().GetResult().Value.Saved.Count, Is.EqualTo(1));
            Assert.That(provider.Writes[1].Snapshot, Is.EqualTo("latest"));
            Assert.That(provider.Writes[2].Snapshot, Is.EqualTo("second"));
            Assert.That(store.TrackedDirtyCount, Is.Zero);
            Assert.That(saver.HasPendingChanges, Is.False);
        }
        finally { store.DisposeAsync().AsTask().WaitAsync(Deadline).GetAwaiter().GetResult(); }
    }

    [Test]
    public void OlderAcknowledgementCannotClearNewCommitAndFailureRetainsOverflow()
    {
        var store = CreateStore();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var provider = new Provider();
            var saver = CreateSaver(store, provider);
            var model = store.Register(new PersistedTrack { Id = 1 });
            model.Title = "old";
            provider.BeforeSave = async () => { entered.TrySetResult(); await release.Task; };
            var first = saver.FlushAsync();
            entered.Task.WaitAsync(Deadline).GetAwaiter().GetResult();
            model.Title = "new";
            store.Register(new PersistedTrack { Id = 2 });
            release.TrySetResult();
            Assert.That(first.WaitAsync(Deadline).GetAwaiter().GetResult().Value.Saved.Single().IsCurrent, Is.False);
            provider.BeforeSave = null;
            provider.Fail = true;
            Assert.That(saver.FlushAsync().WaitAsync(Deadline).GetAwaiter().GetResult().Status, Is.EqualTo(UiResultStatus.Failed));
            Assert.That(store.TrackedDirtyCount, Is.EqualTo(2));
            provider.Fail = false;
            for (int i = 0; i < 2; i++)
                Assert.That(saver.FlushAsync().WaitAsync(Deadline).GetAwaiter().GetResult().Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(provider.Writes[1].Snapshot, Is.EqualTo("new"));
            Assert.That(store.TrackedDirtyCount, Is.Zero);
        }
        finally
        {
            release.TrySetResult();
            store.DisposeAsync().AsTask().WaitAsync(Deadline).GetAwaiter().GetResult();
        }
    }

    [Test]
    public void AutomaticLoopWakesOnCommitAndCanBeCancelledWithoutPolling()
    {
        var store = CreateStore();
        using var stop = new CancellationTokenSource();
        Task<UiResult<int>>? loop = null;
        try
        {
            var provider = new Provider();
            var saver = CreateSaver(store, provider);
            var model = store.Register(new PersistedTrack { Id = 1 }, isDirty: false);
            var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            saver.Saved += (_, _) => saved.TrySetResult();
            loop = saver.RunAutoSaveAsync(TimeSpan.Zero, stop.Token);
            Assert.That(loop.IsCompleted, Is.False);
            model.Title = "automatic";
            saved.Task.WaitAsync(Deadline).GetAwaiter().GetResult();
            Assert.That(store.TrackedDirtyCount, Is.Zero);
            Assert.That(provider.Writes[1].Snapshot, Is.EqualTo("automatic"));
            stop.Cancel();
            Assert.That(loop.WaitAsync(Deadline).GetAwaiter().GetResult().Status, Is.EqualTo(UiResultStatus.Cancelled));
        }
        finally
        {
            stop.Cancel();
            if (loop is not null) loop.WaitAsync(Deadline).GetAwaiter().GetResult();
            store.DisposeAsync().AsTask().WaitAsync(Deadline).GetAwaiter().GetResult();
        }
    }

    [Test, Category("Stress")]
    public void RepeatedConcurrentFlushesPreserveLatestSnapshotAcrossOverflowAndFailedWrites()
    {
        const int count = 128, capacity = 8, batch = 4;
        var store = CreateStore();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var provider = new Provider();
            var saver = new UiQueuedEntitySaver<int, PersistedTrack, string>(store, provider,
                new() { Capacity = capacity, MaximumBatch = batch, FlushThreshold = batch },
                static snapshot => snapshot.Get(PersistedTrack.ObservableKeys.Title));
            var models = Enumerable.Range(1, count).Select(id =>
                store.Register(new PersistedTrack { Id = id }, isDirty: false)).ToArray();
            for (int round = 0; round < 4; round++)
            {
                foreach (var model in models) model.Title = $"first-{round}-{model.Id}";
                entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                release = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var gate = release;
                var ready = entered;
                provider.BeforeSave = async () => { ready.TrySetResult(); await gate.Task; };
                var flush = Task.Run(() => saver.FlushAsync());
                entered.Task.WaitAsync(Deadline).GetAwaiter().GetResult();
                Assert.That(saver.PendingCount, Is.InRange(1, capacity));
                foreach (var model in models)
                {
                    model.Title = $"latest-{round}-{model.Id}";
                    model.Progress++;
                }
                Assert.That(store.TrackedDirtyCount, Is.EqualTo(count));
                Assert.That(store.StrongCount, Is.EqualTo(count));
                release.TrySetResult();
                var stale = flush.WaitAsync(Deadline).GetAwaiter().GetResult();
                Assert.That(stale.Status, Is.EqualTo(UiResultStatus.Succeeded));
                Assert.That(stale.Value.Saved.Count, Is.EqualTo(batch));
                Assert.That(stale.Value.Saved.All(saved => !saved.IsCurrent), Is.True);
                provider.BeforeSave = null;
                provider.Fail = true;
                Assert.That(saver.FlushAsync().WaitAsync(Deadline).GetAwaiter().GetResult().Status, Is.EqualTo(UiResultStatus.Failed));
                Assert.That(store.TrackedDirtyCount, Is.EqualTo(count));
                provider.Fail = false;

                // Concurrent callers must serialize the provider writes through the flush gate.
                int passes = 0;
                while (saver.HasPendingChanges && passes++ < count)
                {
                    var results = Task.WhenAll(Enumerable.Range(0, 4)
                        .Select(_ => Task.Run(() => saver.FlushAsync()))).WaitAsync(Deadline).GetAwaiter().GetResult();
                    Assert.That(results.All(result => result.Status == UiResultStatus.Succeeded), Is.True);
                    Assert.That(saver.PendingCount, Is.LessThanOrEqualTo(capacity));
                }
                Assert.That(saver.HasPendingChanges, Is.False);
                Assert.That(store.TrackedDirtyCount, Is.Zero);
                Assert.That(store.StrongCount, Is.Zero);
                foreach (var model in models)
                    Assert.That(provider.Writes[model.Id].Snapshot, Is.EqualTo(model.Title));
            }
            TestContext.WriteLine($"Persistence: {count} entities, 4 rounds, capacity {capacity}, batch {batch}; {clock.Elapsed.TotalMilliseconds:F1} ms");
        }
        finally
        {
            release.TrySetResult();
            store.DisposeAsync().AsTask().WaitAsync(Deadline).GetAwaiter().GetResult();
        }
    }

    [Test]
    public void AutomaticDrainRespectsBatchLimitAndProviderFailureWithoutLosingTrackedOverflow()
    {
        var store = CreateStore();
        try
        {
            var provider = new Provider { Fail = true };
            var saver = CreateSaver(store, provider);
            var models = Enumerable.Range(1, 3).Select(id => store.Register(new PersistedTrack { Id = id })).ToArray();
            Assert.That(store.DirtyCount, Is.EqualTo(3));
            Assert.Throws<InvalidOperationException>(() => store.DisposeAsync());
            Assert.That(saver.FlushAndCloseAsync().WaitAsync(Deadline).GetAwaiter().GetResult().Error?.Code, Is.EqualTo("test.fail"));
            Assert.That(store.IsClosed, Is.False);
            Assert.That(store.TrackedDirtyCount, Is.EqualTo(3));
            provider.Fail = false;
            Assert.That(saver.FlushAndCloseAsync(1).WaitAsync(Deadline).GetAwaiter().GetResult().Error?.Code, Is.EqualTo("persistence.drain-limit"));
            Assert.That(store.DirtyCount, Is.EqualTo(2));
            Assert.That(store.IsClosed, Is.False);
            models[0].Title = "latest";
            var closed = saver.FlushAndCloseAsync().WaitAsync(Deadline).GetAwaiter().GetResult();
            Assert.That(closed.Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(store.DirtyCount, Is.Zero);
            Assert.That(store.TrackedDirtyCount, Is.Zero);
            Assert.That(store.IsClosed, Is.True);
            Assert.That(provider.Writes[1].Snapshot, Is.EqualTo("latest"));
            Assert.That(provider.Writes.Count, Is.EqualTo(3));
        }
        finally { store.CloseAsync(UiEntityClosePolicy.Discard).AsTask().WaitAsync(Deadline).GetAwaiter().GetResult(); }
    }

    [Test]
    public void CapacityOneRotatesContinuouslyEditedTrackedKeysWithoutLosingLatestSnapshots()
    {
        var store = CreateStore();
        try
        {
            var provider = new Provider();
            var saver = CreateSaver(store, provider);
            var models = Enumerable.Range(1, 8).Select(id => store.Register(new PersistedTrack { Id = id })).ToArray();
            var seen = new List<int>();
            saver.Saved += (_, saved) => seen.Add(saved.Acknowledgement.Key);
            int edit = 0;
            provider.BeforeSave = () =>
            {
                models[0].Title = $"edit-{++edit}";
                return Task.CompletedTask;
            };
            for (int i = 0; i < models.Length; i++)
                Assert.That(saver.FlushAsync().WaitAsync(Deadline).GetAwaiter().GetResult().Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(seen, Is.EqualTo(Enumerable.Range(1, 8)));
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            Assert.That(saver.GetUsage().SupersededConfirmations, Is.EqualTo(1));
            provider.BeforeSave = null;
            var latest = models[0].Title;
            Assert.That(saver.FlushAndCloseAsync().WaitAsync(Deadline).GetAwaiter().GetResult().Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(provider.Writes[1].Snapshot, Is.EqualTo(latest));
            Assert.That(store.DirtyCount, Is.Zero);
        }
        finally { store.CloseAsync(UiEntityClosePolicy.Discard).AsTask().WaitAsync(Deadline).GetAwaiter().GetResult(); }
    }

    [Test]
    public void DirtyPressureDoesNotDropCommittedChangesAndOnlyCurrentAcknowledgementsReleaseWaiters()
    {
        var store = new EntityStore<int, PersistedTrack>(new()
        {
            TrackObservableChanges = true, DirtyHighWatermark = 2,
        });
        try
        {
            var first = store.Register(new PersistedTrack { Id = 1 });
            store.Register(new PersistedTrack { Id = 2 });
            Assert.That(store.GetDirtyUsage().IsUnderPressure, Is.True);
            Assert.That(store.TryGetDirtyTicket(1, out var old), Is.True);
            using var cancel = new CancellationTokenSource();
            var cancelled = store.WaitForDirtyCapacityAsync(cancel.Token);
            var waiting = store.WaitForDirtyCapacityAsync();
            Assert.That(waiting.IsCompleted, Is.False);
            cancel.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () => await cancelled.WaitAsync(Deadline));
            var age = store.GetDirtyUsage().OldestDirtyAge;
            first.Title = "new";
            Assert.That(store.GetDirtyUsage().OldestDirtyAge, Is.GreaterThanOrEqualTo(age));
            Assert.That(store.MarkSaved(1, old), Is.False);
            Assert.That(waiting.IsCompleted, Is.False);
            store.Register(new PersistedTrack { Id = 3 });
            Assert.That(store.DirtyCount, Is.EqualTo(3));
            Assert.That(store.TryGetDirtyTicket(2, out var ticket), Is.True);
            Assert.That(store.MarkSaved(2, ticket), Is.True);
            Assert.That(waiting.IsCompleted, Is.False);
            Assert.That(store.TryGetDirtyTicket(3, out ticket), Is.True);
            Assert.That(store.MarkSaved(3, ticket), Is.True);
            waiting.WaitAsync(Deadline).GetAwaiter().GetResult();
            Assert.That(store.GetDirtyUsage().IsUnderPressure, Is.False);
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            Assert.That(first.Title, Is.EqualTo("new"));
        }
        finally { store.CloseAsync(UiEntityClosePolicy.Discard).AsTask().WaitAsync(Deadline).GetAwaiter().GetResult(); }
    }

    [Test]
    public void AutomaticDelayCanBeCancelledAndExplicitDrainIsNotThrottled()
    {
        var store = CreateStore();
        using var stop = new CancellationTokenSource();
        Task<UiResult<int>>? loop = null;
        try
        {
            var provider = new Provider();
            var saver = new UiQueuedEntitySaver<int, PersistedTrack, string>(store, provider,
                new() { Capacity = 1, MaximumBatch = 1, FlushThreshold = 1, AutomaticBatchDelay = TimeSpan.FromMinutes(1) },
                static snapshot => snapshot.Get(PersistedTrack.ObservableKeys.Title));
            store.Register(new PersistedTrack { Id = 1 });
            store.Register(new PersistedTrack { Id = 2 });
            var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            saver.Saved += (_, _) => saved.TrySetResult();
            loop = saver.RunAutoSaveAsync(TimeSpan.Zero, stop.Token);
            saved.Task.WaitAsync(Deadline).GetAwaiter().GetResult();
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            stop.Cancel();
            Assert.That(loop.WaitAsync(Deadline).GetAwaiter().GetResult().Status, Is.EqualTo(UiResultStatus.Cancelled));
            Assert.That(saver.FlushAndCloseAsync().WaitAsync(Deadline).GetAwaiter().GetResult().Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(provider.Writes.Count, Is.EqualTo(2));
        }
        finally
        {
            stop.Cancel();
            if (loop is not null) loop.WaitAsync(Deadline).GetAwaiter().GetResult();
            store.CloseAsync(UiEntityClosePolicy.Discard).AsTask().WaitAsync(Deadline).GetAwaiter().GetResult();
        }
    }

    private static EntityStore<int, PersistedTrack> CreateStore() =>
        new(new() { TrackObservableChanges = true, StrongCapacity = 0 },
            static (id, _) => ValueTask.FromResult<PersistedTrack?>(new PersistedTrack { Id = id }));

    private static UiQueuedEntitySaver<int, PersistedTrack, string> CreateSaver(EntityStore<int, PersistedTrack> store, Provider provider) =>
        new(store, provider, new() { Capacity = 1, MaximumBatch = 1, FlushThreshold = 1 },
            static snapshot => snapshot.Get(PersistedTrack.ObservableKeys.Title));

    private sealed class Provider : IUiEntityPersistenceProvider<int, string>
    {
        internal Dictionary<int, UiEntityWrite<int, string>> Writes { get; } = [];
        internal Func<Task>? BeforeSave { get; set; }
        internal bool Fail { get; set; }

        public ValueTask<UiResult<UiStoredEntity<string>?>> LoadAsync(int key, CancellationToken cancellationToken) =>
            ValueTask.FromResult(UiResult<UiStoredEntity<string>?>.Success(null));

        public async ValueTask<UiResult<IReadOnlyList<UiEntitySaveAck<int>>>> SaveAsync(
            IReadOnlyList<UiEntityWrite<int, string>> writes, CancellationToken cancellationToken)
        {
            if (BeforeSave is { } before) await before().WaitAsync(cancellationToken);
            if (Fail) return UiResult<IReadOnlyList<UiEntitySaveAck<int>>>.Failure(new UiError("test.fail", "Failed"));
            foreach (var write in writes) Writes[write.Key] = write;
            return UiResult<IReadOnlyList<UiEntitySaveAck<int>>>.Success(
                writes.Select(static write => new UiEntitySaveAck<int>(write.Key, write.Revision, write.DirtyTicket)).ToArray());
        }

        public ValueTask<UiResult<long>> DeleteAsync(UiEntityDelete<int> deletion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

[ObservableObject, Entity]
internal sealed partial class PersistedTrack
{
    [EntityKey] public int Id { get; init; }
    [Observable] public partial string Title { get; set; } = "initial";
    [Observable, Transient] public partial int Progress { get; set; }
    [Computed(nameof(Compute), nameof(Progress))] public partial int DoubleProgress { get; }
    private int Compute() => Progress * 2;
}
