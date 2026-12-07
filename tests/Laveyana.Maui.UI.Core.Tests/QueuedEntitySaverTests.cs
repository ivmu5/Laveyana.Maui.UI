using Laveyana.Maui.UI.State.Entities;
using Laveyana.Maui.UI.State.Persistence;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class QueuedEntitySaverTests
{
    [Test]
    public async Task RetentionClockFailureDoesNotResendAnAcknowledgedWrite()
    {
        var clock = new InterruptibleRetentionClock();
        await using var store = new EntityStore<int, Record>(new() { ClosePolicy = UiEntityClosePolicy.Discard }, clock: clock);
        store.Register(new Record(1));
        var provider = new MemoryProvider();
        int writes = 0;
        provider.Intercept = (batch, _) =>
        {
            writes++;
            var result = provider.Save(batch);
            clock.Unavailable = true;
            return Task.FromResult(result);
        };
        var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider);
        Assert.That(store.TryGetDirtyTicket(1, out long ticket), Is.True);
        Assert.That(saver.TryEnqueue(new(1, 1, ticket, "saved")), Is.True);

        var result = await saver.FlushAsync();

        Assert.That(result.Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(result.Value.Saved.Single().IsCurrent, Is.True);
        Assert.That(store.TryGetDirtyTicket(1, out _), Is.False);
        Assert.That(saver.PendingCount, Is.Zero);
        Assert.That((await saver.FlushAsync()).Value.Saved, Is.Empty);
        Assert.That(writes, Is.EqualTo(1));
        Assert.That((await provider.LoadAsync(1, default)).Value!.Snapshot, Is.EqualTo("saved"));
    }

    [Test]
    public async Task RejectionAndExceptionLeaveTheItemDirtyUntilAConfirmedWrite()
    {
        await using var store = new EntityStore<int, Record>();
        store.Register(new Record(1));
        int attempts = 0;
        var provider = new MemoryProvider();
        provider.Intercept = (writes, _) => ++attempts switch
        {
            1 => Task.FromResult(UiResult<IReadOnlyList<UiEntitySaveAck<int>>>.Failure(new UiError("fake.denied", "Denied"))),
            2 => throw new InvalidOperationException("Storage error"),
            _ => Task.FromResult(provider.Save(writes)),
        };

        var queue = new UiQueuedEntitySaver<int, Record, string>(store, provider);
        Assert.That(store.TryGetDirtyTicket(1, out long ticket), Is.True);
        Assert.That(queue.TryEnqueue(new(1, 3, ticket, "first")), Is.True);
        Assert.That(queue.TryEnqueue(new(1, 4, ticket, "same ticket")), Is.False);
        var saved = new List<UiEntitySaved<int>>();
        queue.Saved += (_, change) => saved.Add(change);

        Assert.That((await queue.FlushAsync()).Error?.Code, Is.EqualTo("fake.denied"));
        Assert.That((await queue.FlushAsync()).Error?.Code, Is.EqualTo("persistence.provider"));
        Assert.That(queue.PendingCount, Is.EqualTo(1));
        Assert.That(store.TryGetDirtyTicket(1, out long stillDirty), Is.True);
        Assert.That(stillDirty, Is.EqualTo(ticket));
        Assert.That(saved, Is.Empty);

        var result = await queue.FlushAsync();
        Assert.That(result.Value.Saved.Single().IsCurrent, Is.True);
        Assert.That(queue.PendingCount, Is.Zero);
        Assert.That(store.TryGetDirtyTicket(1, out _), Is.False);
        Assert.That(saved.Single().Acknowledgement.Revision, Is.EqualTo(3));
        Assert.That((await provider.LoadAsync(1, default)).Value!.Snapshot, Is.EqualTo("first"));
        Assert.That((await provider.DeleteAsync(new(1, 2), default)).Status, Is.EqualTo(UiResultStatus.Failed));
        Assert.That((await provider.DeleteAsync(new(1, 3), default)).Value, Is.EqualTo(4));
        Assert.That((await provider.LoadAsync(1, default)).Value, Is.Null);
    }

    [Test]
    public async Task ASecondFlushWaitsAndAnOlderAcknowledgementCannotClearNewEdits()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var store = new EntityStore<int, Record>();
        store.Register(new Record(1));
        var provider = new MemoryProvider();
        int attempts = 0;
        provider.Intercept = async (writes, stopping) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(stopping);
            }
            return provider.Save(writes);
        };
        var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider);
        Assert.That(store.TryGetDirtyTicket(1, out long original), Is.True);
        Assert.That(saver.TryEnqueue(new(1, 1, original, "old")), Is.True);
        var first = saver.FlushAsync();
        Task<UiResult<UiEntityFlushReport<int>>>? second = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            long newer = store.MarkDirty(1);
            Assert.That(saver.TryEnqueue(new(1, 2, newer, "new")), Is.True);
            second = saver.FlushAsync();
            Assert.That(second.IsCompleted, Is.False);
        }
        finally { release.TrySetResult(); }

        Assert.That((await first).Value.Saved.Single().IsCurrent, Is.False);
        Assert.That((await second!).Value.Saved.Single().IsCurrent, Is.True);
        Assert.That(attempts, Is.EqualTo(2));
        Assert.That(store.TryGetDirtyTicket(1, out _), Is.False);
        Assert.That((await provider.LoadAsync(1, default)).Value!.Snapshot, Is.EqualTo("new"));
    }

    [Test]
    public async Task InvalidAndPartialAcknowledgementsPreserveUnconfirmedTickets()
    {
        await using var store = new EntityStore<int, Record>(new() { ClosePolicy = UiEntityClosePolicy.Discard });
        store.Register(new Record(1));
        store.Register(new Record(2));
        store.Register(new Record(3));
        var provider = new MemoryProvider();
        var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider,
            new() { Capacity = 2, MaximumBatch = 2, FlushThreshold = 2 });

        Assert.That(store.TryGetDirtyTicket(1, out long first), Is.True);
        Assert.That(store.TryGetDirtyTicket(2, out long second), Is.True);
        Assert.That(store.TryGetDirtyTicket(3, out long third), Is.True);
        Assert.That(saver.TryEnqueue(new(1, 2, first, "first")), Is.True);
        Assert.That(saver.TryEnqueue(new(2, 1, second, "second")), Is.True);
        Assert.That(saver.TryEnqueue(new(3, 1, third, "third")), Is.False);
        Assert.That(saver.IsFlushDue, Is.True);

        provider.Intercept = (_, _) => Task.FromResult(Acknowledge([new(1, 2, first), new(1, 2, first)]));
        Assert.That((await saver.FlushAsync()).Error?.Code, Is.EqualTo("persistence.acknowledgement"));
        Assert.That(store.TryGetDirtyTicket(1, out _), Is.True);

        provider.Intercept = (writes, _) => Task.FromResult(provider.Save(writes.Where(write => write.Key == 1).ToArray()));
        Assert.That((await saver.FlushAsync()).Value.Saved.Single().Acknowledgement.Key, Is.EqualTo(1));
        Assert.That(store.TryGetDirtyTicket(1, out _), Is.False);
        Assert.That(store.TryGetDirtyTicket(2, out _), Is.True);
        Assert.That(store.TryGetDirtyTicket(3, out _), Is.True);
        Assert.That(saver.PendingCount, Is.EqualTo(1));
        Assert.That(saver.IsFlushDue, Is.False);
    }

    [Test]
    public async Task CancellationKeepsPendingDataAndObserverFailureLeavesTheSaveAcknowledged()
    {
        await using var store = new EntityStore<int, Record>();
        store.Register(new Record(3));
        var provider = new MemoryProvider { Intercept = (_, _) => throw new OperationCanceledException() };
        var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider);
        Assert.That(store.TryGetDirtyTicket(3, out long ticket), Is.True);
        Assert.That(saver.TryEnqueue(new(3, 1, ticket, "item")), Is.True);
        Assert.That((await saver.FlushAsync()).Status, Is.EqualTo(UiResultStatus.Cancelled));
        Assert.That(saver.PendingCount, Is.EqualTo(1));
        Assert.That(store.TryGetDirtyTicket(3, out _), Is.True);
        provider.Intercept = null;
        saver.Saved += (_, _) => throw new InvalidOperationException("Observer error");

        var committed = await saver.FlushAsync();
        Assert.That(committed.Value.ObserverFailures.Single().Message, Is.EqualTo("Observer error"));
        Assert.That(saver.PendingCount, Is.Zero);
        Assert.That(store.TryGetDirtyTicket(3, out _), Is.False);
    }

    [Test]
    public async Task ClosingCannotDiscardInFlightOrQueuedSavesAndProviderCannotReenter()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new EntityStore<int, Record>();
        try
        {
            store.Register(new Record(1));
            var provider = new MemoryProvider();
            var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider);
            Assert.That(store.TryGetDirtyTicket(1, out long ticket), Is.True);
            Assert.That(saver.TryEnqueue(new(1, 1, ticket, "value")), Is.True);
            provider.Intercept = async (writes, token) =>
            {
                Assert.That((await saver.FlushAsync(token).WaitAsync(TimeSpan.FromSeconds(10))).Error?.Code,
                    Is.EqualTo("persistence.reentrant"));
                Assert.That((await saver.FlushAndCloseAsync(cancellationToken: token)).Error?.Code, Is.EqualTo("persistence.reentrant"));
                Assert.Throws<InvalidOperationException>(() => store.CloseAsync(UiEntityClosePolicy.Discard));
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
                return provider.Save(writes);
            };
            var first = saver.FlushAsync();
            Task<UiResult<UiEntityFlushReport<int>>>? second = null;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                second = saver.FlushAsync();
                Assert.That(store.ActiveSaveCount, Is.EqualTo(2));
                Assert.Throws<InvalidOperationException>(() => store.CloseAsync(UiEntityClosePolicy.Discard));
                Assert.That(store.IsClosed, Is.False);
            }
            finally { release.TrySetResult(); }
            Assert.That((await first.WaitAsync(TimeSpan.FromSeconds(10))).Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That((await second!.WaitAsync(TimeSpan.FromSeconds(10))).Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(store.ActiveSaveCount, Is.Zero);
            Assert.That(store.DirtyCount, Is.Zero);
            Assert.That((await saver.FlushAndCloseAsync()).Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(store.IsClosed, Is.True);
            Assert.That((await saver.FlushAsync()).Error?.Code, Is.EqualTo("persistence.closed"));
        }
        finally { release.TrySetResult(); await store.CloseAsync(UiEntityClosePolicy.Discard); }
    }

    [Test]
    public async Task DrainRetainsUnqueuedManualTicketsAndCanBeRetried()
    {
        var store = new EntityStore<int, Record>();
        try
        {
            store.Register(new Record(1));
            store.Register(new Record(2));
            var provider = new MemoryProvider();
            var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider);
            Assert.That(store.TryGetDirtyTicket(1, out long first), Is.True);
            Assert.That(saver.TryEnqueue(new(1, 1, first, "first")), Is.True);
            Assert.That((await saver.FlushAndCloseAsync()).Error?.Code, Is.EqualTo("persistence.unsaved"));
            Assert.That(store.IsClosed, Is.False);
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            Assert.That(store.TryGetDirtyTicket(2, out long second), Is.True);
            Assert.That(saver.TryEnqueue(new(2, 1, second, "second")), Is.True);
            var closed = await saver.FlushAndCloseAsync();
            Assert.That(closed.Value, Is.EqualTo(1L));
            Assert.That(store.IsClosed, Is.True);
            Assert.That((await provider.LoadAsync(1, default)).Value!.Snapshot, Is.EqualTo("first"));
            Assert.That((await provider.LoadAsync(2, default)).Value!.Snapshot, Is.EqualTo("second"));
        }
        finally { await store.CloseAsync(UiEntityClosePolicy.Discard); }
    }

    [Test]
    public async Task ZeroAcknowledgementsAndCancellationLeaveDataAvailableForRetry()
    {
        var store = new EntityStore<int, Record>();
        try
        {
            store.Register(new Record(1));
            var provider = new MemoryProvider { Intercept = (_, _) => Task.FromResult(Acknowledge([])) };
            var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider);
            Assert.That(store.TryGetDirtyTicket(1, out long ticket), Is.True);
            Assert.That(saver.TryEnqueue(new(1, 1, ticket, "value")), Is.True);
            Assert.That((await saver.FlushAndCloseAsync()).Error?.Code, Is.EqualTo("persistence.no-progress"));
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            Assert.That((await saver.FlushAndCloseAsync(cancellationToken: cancel.Token)).Status, Is.EqualTo(UiResultStatus.Cancelled));
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            Assert.That(store.IsClosed, Is.False);
            provider.Intercept = null;
            Assert.That((await saver.FlushAndCloseAsync()).Status, Is.EqualTo(UiResultStatus.Succeeded));
        }
        finally { await store.CloseAsync(UiEntityClosePolicy.Discard); }
    }

    [Test]
    public async Task SavedObserverCannotReenterFlushAndDiscardCannotBeReportedAsSuccessfulDrain()
    {
        var store = new EntityStore<int, Record>();
        try
        {
            store.Register(new Record(1));
            var provider = new MemoryProvider();
            var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider);
            Assert.That(store.TryGetDirtyTicket(1, out long ticket), Is.True);
            Assert.That(saver.TryEnqueue(new(1, 1, ticket, "value")), Is.True);
            string? nestedError = null;
            saver.Saved += (_, _) =>
            {
                nestedError = saver.FlushAsync().GetAwaiter().GetResult().Error?.Code;
                Assert.Throws<InvalidOperationException>(() => store.DisposeAsync());
            };
            var saved = await saver.FlushAsync();
            Assert.That(saved.Value.ObserverFailures, Is.Empty);
            Assert.That(nestedError, Is.EqualTo("persistence.reentrant"));
            Assert.That(store.DirtyCount, Is.Zero);
            store.Register(new Record(2));
            await store.CloseAsync(UiEntityClosePolicy.Discard);
            Assert.That((await saver.FlushAndCloseAsync()).Error?.Code, Is.EqualTo("persistence.closed"));
        }
        finally { await store.CloseAsync(UiEntityClosePolicy.Discard); }
    }

    [Test]
    public async Task FailedAndPartialBatchesYieldQueuePositionWithoutDiscardingManualWrites()
    {
        await using var store = new EntityStore<int, Record>(new() { DirtyHighWatermark = 3, ClosePolicy = UiEntityClosePolicy.Discard });
        var provider = new MemoryProvider();
        var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider,
            new() { Capacity = 3, MaximumBatch = 1, FlushThreshold = 1 });
        for (int id = 1; id <= 4; id++)
        {
            store.Register(new Record(id));
            Assert.That(store.TryGetDirtyTicket(id, out var ticket), Is.True);
            Assert.That(saver.TryEnqueue(new(id, 1, ticket, $"value-{id}")), Is.EqualTo(id <= 3));
        }
        var seen = new List<int>();
        provider.Intercept = (writes, _) =>
        {
            int id = writes.Single().Key;
            seen.Add(id);
            if (seen.Count == 1) return Task.FromResult(UiResult<IReadOnlyList<UiEntitySaveAck<int>>>.Failure(new("test.failed", "failure")));
            if (seen.Count == 2) return Task.FromResult(Acknowledge([]));
            return Task.FromResult(provider.Save(writes));
        };
        Assert.That((await saver.FlushAsync()).Error?.Code, Is.EqualTo("test.failed"));
        Assert.That(saver.GetUsage().LastErrorCode, Is.EqualTo("test.failed"));
        Assert.That((await saver.FlushAsync()).Value.Saved, Is.Empty);
        Assert.That(store.DirtyCount, Is.EqualTo(4));
        Assert.That((await saver.FlushAsync()).Value.Saved.Single().Acknowledgement.Key, Is.EqualTo(3));
        Assert.That(store.TryGetDirtyTicket(4, out var fourth), Is.True);
        Assert.That(saver.TryEnqueue(new(4, 1, fourth, "value-4")), Is.True);
        for (int i = 0; i < 3; i++) Assert.That((await saver.FlushAsync()).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(seen, Is.EqualTo(new[] { 1, 2, 3, 1, 2, 4 }));
        var usage = saver.GetUsage();
        Assert.That(usage.FlushAttempts, Is.EqualTo(6));
        Assert.That(usage.FailedFlushes, Is.EqualTo(1));
        Assert.That(usage.ConfirmedWrites, Is.EqualTo(4));
        Assert.That(usage.CapacityRejections, Is.EqualTo(1));
        Assert.That(usage.LastErrorCode, Is.Null);
        Assert.That(usage.PendingCount, Is.Zero);
        Assert.That(store.GetDirtyUsage().OldestDirtyAge, Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public async Task ClosingStoreWakesPressureWaitersAndProviderCannotWaitForItsOwnCapacity()
    {
        await using var store = new EntityStore<int, Record>(new()
        {
            DirtyHighWatermark = 1, ClosePolicy = UiEntityClosePolicy.Discard,
        });
        store.Register(new Record(1));
        var provider = new MemoryProvider();
        var saver = new UiQueuedEntitySaver<int, Record, string>(store, provider);
        Assert.That(store.TryGetDirtyTicket(1, out var ticket), Is.True);
        Assert.That(saver.TryEnqueue(new(1, 1, ticket, "value")), Is.True);
        provider.Intercept = (_, _) =>
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () => await store.WaitForDirtyCapacityAsync());
            return Task.FromResult(Acknowledge([]));
        };
        var wait = store.WaitForDirtyCapacityAsync();
        Assert.That(wait.IsCompleted, Is.False);
        Assert.That((await saver.FlushAsync()).Status, Is.EqualTo(UiResultStatus.Succeeded));
        await store.CloseAsync(UiEntityClosePolicy.Discard);
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await wait.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private static UiResult<IReadOnlyList<UiEntitySaveAck<int>>> Acknowledge(IReadOnlyList<UiEntitySaveAck<int>> items) =>
        UiResult<IReadOnlyList<UiEntitySaveAck<int>>>.Success(items);

    private sealed record Record(int EntityKey) : IUiEntity<int>;

    private sealed class InterruptibleRetentionClock : TimeProvider
    {
        internal bool Unavailable { get; set; }
        public override long GetTimestamp() => Unavailable ? throw new InvalidOperationException("Clock unavailable.") : 1;
    }

    private sealed class MemoryProvider : IUiEntityPersistenceProvider<int, string>
    {
        private readonly Dictionary<int, UiStoredEntity<string>> _saved = [];
        internal Func<IReadOnlyList<UiEntityWrite<int, string>>, CancellationToken, Task<UiResult<IReadOnlyList<UiEntitySaveAck<int>>>>>? Intercept { get; set; }

        public ValueTask<UiResult<UiStoredEntity<string>?>> LoadAsync(int key, CancellationToken cancellationToken) =>
            ValueTask.FromResult(UiResult<UiStoredEntity<string>?>.Success(_saved.GetValueOrDefault(key)));

        public ValueTask<UiResult<IReadOnlyList<UiEntitySaveAck<int>>>> SaveAsync(
            IReadOnlyList<UiEntityWrite<int, string>> writes, CancellationToken cancellationToken) =>
            Intercept is { } intercept ? new(intercept(writes, cancellationToken)) : ValueTask.FromResult(Save(writes));

        internal UiResult<IReadOnlyList<UiEntitySaveAck<int>>> Save(IReadOnlyList<UiEntityWrite<int, string>> writes)
        {
            foreach (var write in writes) _saved[write.Key] = new(write.Revision, write.Snapshot);
            return Acknowledge(writes.Select(write => new UiEntitySaveAck<int>(write.Key, write.Revision, write.DirtyTicket)).ToArray());
        }

        public ValueTask<UiResult<long>> DeleteAsync(UiEntityDelete<int> deletion, CancellationToken cancellationToken)
        {
            if (!_saved.TryGetValue(deletion.Key, out var stored) || stored.Revision != deletion.ExpectedRevision)
                return ValueTask.FromResult(UiResult<long>.Failure(new UiError("fake.conflict", "Revision conflict")));
            _saved.Remove(deletion.Key);
            return ValueTask.FromResult(UiResult<long>.Success(stored.Revision + 1));
        }
    }
}
