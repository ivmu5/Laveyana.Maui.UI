using System.Diagnostics;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.State.Entities;

namespace Laveyana.Maui.UI.State.Persistence;

/// <summary>Controls the size and scheduling threshold of a save queue.</summary>
public sealed class UiEntitySavePolicy
{
    /// <summary>Gets the maximum number of distinct keys awaiting a save.</summary>
    public int Capacity { get; init; } = 256;

    /// <summary>Gets the maximum number of writes sent in one flush.</summary>
    public int MaximumBatch { get; init; } = 64;

    /// <summary>Gets the pending count at which the application should schedule a flush.</summary>
    public int FlushThreshold { get; init; } = 16;

    /// <summary>Gets the delay between automatic batches while work remains. Explicit flushes are not throttled.</summary>
    public TimeSpan AutomaticBatchDelay { get; init; }
}

/// <summary>Reports a confirmed write and whether the same dirty ticket was still current.</summary>
/// <param name="Acknowledgement">The write confirmed by the provider.</param>
/// <param name="IsCurrent">Whether the confirmation cleared the current dirty ticket.</param>
public sealed record UiEntitySaved<TKey>(UiEntitySaveAck<TKey> Acknowledgement, bool IsCurrent) where TKey : notnull;

/// <summary>Reports confirmations from a flush and any failures from save observers.</summary>
/// <param name="Saved">The writes confirmed by the provider.</param>
/// <param name="ObserverFailures">Failures from notifications after acknowledgement.</param>
public sealed record UiEntityFlushReport<TKey>(IReadOnlyList<UiEntitySaved<TKey>> Saved, IReadOnlyList<Exception> ObserverFailures) where TKey : notnull;

/// <summary>Coalesces queued snapshots by key and acknowledges only provider-confirmed writes.</summary>
/// <remarks>Capture and enqueue immutable snapshots on the model owner. Flush explicitly from the application's job policy.</remarks>
public sealed class UiQueuedEntitySaver<TKey, TEntity, TSnapshot> where TKey : notnull where TEntity : class
{
    private readonly EntityStore<TKey, TEntity> _store;
    private readonly IUiEntityPersistenceProvider<TKey, TSnapshot> _provider;
    private readonly UiEntitySavePolicy _policy;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _flush = new(1, 1);
    private readonly Dictionary<TKey, PendingWrite> _pending;
    private readonly LinkedList<PendingWrite> _order = new();
    private long _attempts, _failed, _cancelled, _confirmed, _stale, _rejected;
    private TimeSpan _lastDuration;
    private string? _lastErrorCode;
    private readonly Func<UiStateSnapshot, TSnapshot>? _snapshotSelector;
    private int _autoSaveRunning;

    /// <summary>Creates a bounded save queue for an entity store and a persistence provider.</summary>
    public UiQueuedEntitySaver(EntityStore<TKey, TEntity> store, IUiEntityPersistenceProvider<TKey, TSnapshot> provider,
        UiEntitySavePolicy? policy = null, Func<UiStateSnapshot, TSnapshot>? snapshotSelector = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _policy = policy ?? new();
        if (snapshotSelector is not null && !store.TracksObservableChanges)
            throw new ArgumentException("Automatic snapshots require TrackObservableChanges on the store.", nameof(snapshotSelector));
        _snapshotSelector = snapshotSelector;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_policy.Capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_policy.MaximumBatch);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_policy.FlushThreshold);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_policy.FlushThreshold, _policy.Capacity);
        ArgumentOutOfRangeException.ThrowIfLessThan(_policy.AutomaticBatchDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_policy.AutomaticBatchDelay, TimeSpan.FromMilliseconds(uint.MaxValue - 1));
        _pending = new(_store.KeyComparer);
    }

    /// <summary>Occurs after a provider confirms a write, on the context executing the flush continuation.</summary>
    public event EventHandler<UiEntitySaved<TKey>>? Saved;

    /// <summary>Gets the number of keys awaiting a save, including writes currently in flight.</summary>
    public int PendingCount { get { lock (_gate) return _pending.Count; } }

    /// <summary>Samples queue counters and flush latency without exposing entity keys or payloads.</summary>
    public UiEntitySaveUsage GetUsage()
    {
        lock (_gate) return new(_pending.Count, _policy.Capacity, _attempts, _failed, _cancelled,
            _confirmed, _stale, _rejected, _lastDuration, _lastErrorCode);
    }

    /// <summary>Gets whether the queue has reached the configured scheduling threshold.</summary>
    public bool IsFlushDue => PendingCount >= _policy.FlushThreshold ||
        (_snapshotSelector is not null && _store.TrackedDirtyCount >= _policy.FlushThreshold);

    /// <summary>Gets whether the queue or automatically tracked store has unsaved changes.</summary>
    public bool HasPendingChanges => PendingCount != 0 || (_snapshotSelector is not null && _store.TrackedDirtyCount != 0);

    /// <summary>Queues a snapshot with the current dirty ticket. Returns false if the ticket is stale or capacity is exhausted.</summary>
    public bool TryEnqueue(UiEntityWrite<TKey, TSnapshot> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(write.Key);
        ArgumentOutOfRangeException.ThrowIfNegative(write.Revision);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(write.DirtyTicket);
        lock (_gate)
        {
            if (!_store.TryGetDirtyTicket(write.Key, out long ticket) || ticket != write.DirtyTicket) return false;
            if (_pending.TryGetValue(write.Key, out var current))
            {
                if (current.Write.DirtyTicket == write.DirtyTicket) return current.Write.Revision == write.Revision;
                current.Write = write;
                return true;
            }
            if (_pending.Count == _policy.Capacity) { _rejected++; return false; }
            var pending = new PendingWrite(write);
            pending.Position = _order.AddLast(pending);
            _pending.Add(write.Key, pending);
            return true;
        }
    }

    /// <summary>Flushes one batch. Unacknowledged snapshots and newer dirty tickets stay available for retry.</summary>
    public async Task<UiResult<UiEntityFlushReport<TKey>>> FlushAsync(CancellationToken cancellationToken = default)
    {
        if (UiPersistenceCallbackScope.IsActive)
            return Failure("persistence.reentrant", "A persistence callback cannot await another flush.");
        if (cancellationToken.IsCancellationRequested) return UiResult<UiEntityFlushReport<TKey>>.Cancelled();
        if (!_store.TryBeginSave()) return Failure("persistence.closed", "The entity store was closed.");
        using var callback = UiPersistenceCallbackScope.Enter();
        long started = Stopwatch.GetTimestamp();
        try
        {
            var result = await FlushCoreAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _attempts++;
                _lastDuration = Stopwatch.GetElapsedTime(started);
                _lastErrorCode = result.Error?.Code;
                if (result.Status == UiResultStatus.Cancelled) _cancelled++;
                else if (result.TryGetValue(out var report))
                {
                    _confirmed += report.Saved.Count;
                    foreach (var item in report.Saved) if (!item.IsCurrent) _stale++;
                }
                else _failed++;
            }
            return result;
        }
        finally { _store.EndSave(); }
    }

    private async Task<UiResult<UiEntityFlushReport<TKey>>> FlushCoreAsync(CancellationToken cancellationToken)
    {
        try { await _flush.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return UiResult<UiEntityFlushReport<TKey>>.Cancelled(); }

        IReadOnlyList<UiEntitySaved<TKey>> saved;
        try
        {
            FillFromTrackedStore();
            UiEntityWrite<TKey, TSnapshot>[] writes;
            lock (_gate) writes = TakeBatch();
            foreach (var write in writes) _store.RotateTrackedDirty(write.Key);
            if (writes.Length == 0) return UiResult<UiEntityFlushReport<TKey>>.Success(new([], []));
            var result = await _provider.SaveAsync(Array.AsReadOnly(writes), cancellationToken).ConfigureAwait(false);
            if (result.Status == UiResultStatus.Cancelled) return UiResult<UiEntityFlushReport<TKey>>.Cancelled();
            if (!result.TryGetValue(out var acknowledgements)) return UiResult<UiEntityFlushReport<TKey>>.Failure(result.Error!);
            var confirmed = ValidateAcknowledgements(writes, acknowledgements);
            if (confirmed is null) return Failure("persistence.acknowledgement", "The provider confirmed an unknown or duplicate write.");
            var notifications = new List<UiEntitySaved<TKey>>(confirmed.Length);
            lock (_gate)
            {
                foreach (var acknowledgement in confirmed)
                {
                    bool current = _store.MarkSaved(acknowledgement.Key, acknowledgement.DirtyTicket);
                    if (_pending.TryGetValue(acknowledgement.Key, out var write) && write.Write.DirtyTicket == acknowledgement.DirtyTicket)
                    {
                        _pending.Remove(acknowledgement.Key);
                        _order.Remove(write.Position!);
                    }
                    notifications.Add(new(acknowledgement, current));
                }
            }
            saved = notifications.AsReadOnly();
        }
        catch (OperationCanceledException) { return UiResult<UiEntityFlushReport<TKey>>.Cancelled(); }
        catch (Exception error)
        {
            return Failure("persistence.provider", string.IsNullOrWhiteSpace(error.Message) ? "The persistence provider failed." : error.Message);
        }
        finally { _flush.Release(); }

        var failures = new List<Exception>();
        if (Saved is { } handlers)
        {
            var observers = handlers.GetInvocationList();
            foreach (var confirmation in saved)
            {
                foreach (EventHandler<UiEntitySaved<TKey>> observer in observers)
                {
                    try { observer(this, confirmation); }
                    catch (Exception error) { failures.Add(error); }
                }
            }
        }
        return UiResult<UiEntityFlushReport<TKey>>.Success(new(saved, failures.AsReadOnly()));
    }

    /// <summary>Drains bounded save batches and closes the store only when every dirty ticket is acknowledged.</summary>
    /// <remarks>Quiesce model producers and stop/join automatic saving before calling. The limit prevents
    /// unbounded shutdown under continuous edits or partial progress. Failure or cancellation before
    /// accepted shutdown leaves the store open; already confirmed writes remain confirmed.
    /// The caller must handle the result before disposing the surrounding DI scope.</remarks>
    public async Task<UiResult<long>> FlushAndCloseAsync(int maximumBatches = 1024, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBatches);
        if (UiPersistenceCallbackScope.IsActive)
            return UiResult<long>.Failure(new("persistence.reentrant", "A persistence callback cannot join shutdown."));
        if (_store.IsClosed) return UiResult<long>.Failure(new("persistence.closed", "The entity store was closed."));
        long confirmed = 0;
        for (int batch = 0; ; batch++)
        {
            if (cancellationToken.IsCancellationRequested) return UiResult<long>.Cancelled();
            if (!HasPendingChanges)
            {
                if (_store.DirtyCount != 0)
                    return UiResult<long>.Failure(new("persistence.unsaved", "Dirty entities have no queued snapshot. Capture and enqueue them before closing."));
                try
                {
                    await _store.CloseAfterDrainAsync().ConfigureAwait(false);
                    return UiResult<long>.Success(confirmed);
                }
                catch (Exception failure)
                {
                    return UiResult<long>.Failure(new("persistence.close", string.IsNullOrWhiteSpace(failure.Message)
                        ? "The entity store could not close." : failure.Message));
                }
            }

            if (batch == maximumBatches)
                return UiResult<long>.Failure(new("persistence.drain-limit", "The bounded shutdown drain did not finish. Retry after quiescing producers."));
            var result = await FlushAsync(cancellationToken).ConfigureAwait(false);
            if (result.Status == UiResultStatus.Cancelled) return UiResult<long>.Cancelled();
            if (!result.TryGetValue(out var report)) return UiResult<long>.Failure(result.Error!);
            confirmed += report.Saved.Count;
            if (report.Saved.Count == 0 && HasPendingChanges)
                return UiResult<long>.Failure(new("persistence.no-progress", "No pending write was acknowledged; retry with backoff."));
        }
    }

    // Under the queue lock: attempted keys yield their position, even on failure.
    private UiEntityWrite<TKey, TSnapshot>[] TakeBatch()
    {
        var writes = new UiEntityWrite<TKey, TSnapshot>[Math.Min(_order.Count, _policy.MaximumBatch)];
        for (int i = 0; i < writes.Length; i++)
        {
            var node = _order.First!;
            writes[i] = node.Value.Write;
            _order.RemoveFirst();
            _order.AddLast(node);
        }
        return writes;
    }

    private sealed class PendingWrite(UiEntityWrite<TKey, TSnapshot> write)
    {
        internal UiEntityWrite<TKey, TSnapshot> Write = write;
        internal LinkedListNode<PendingWrite>? Position;
    }

    // Called with the flush semaphore, never with the store lock. Refresh existing keys first,
    // then admit new dirty keys up to the configured capacity. Unadmitted entities remain dirty.
    private void FillFromTrackedStore()
    {
        if (_snapshotSelector is null) return;
        UiEntityWrite<TKey, TSnapshot>[] pending;
        lock (_gate) pending = _order.Select(static item => item.Write).ToArray();
        foreach (var old in pending)
        {
            var current = _store.CaptureTrackedDirty(old.Key);
            if (current is not null && current.Ticket != old.DirtyTicket)
                EnqueueTracked(current);
        }
        if (PendingCount >= _policy.Capacity) return;
        foreach (var write in _store.CaptureTrackedDirty(_policy.Capacity))
        {
            bool alreadyQueued;
            lock (_gate) alreadyQueued = _pending.TryGetValue(write.Key, out var old) && old.Write.DirtyTicket == write.Ticket;
            if (!alreadyQueued) EnqueueTracked(write);
            if (PendingCount >= _policy.Capacity) break;
        }
    }

    private void EnqueueTracked(EntityStore<TKey, TEntity>.TrackedWrite write) =>
        TryEnqueue(new(write.Key, write.Snapshot.Revision, write.Ticket, _snapshotSelector!(write.Snapshot)));

    /// <summary>Waits for dirty state, coalesces changes and flushes bounded batches until cancelled or a provider error occurs.</summary>
    /// <remarks>Run once per saver under an external lifetime, without holding CPU or I/O permits while waiting.
    /// On failure the caller may restart with its retry policy. This method does not start detached work.</remarks>
    public async Task<UiResult<int>> RunAutoSaveAsync(TimeSpan coalesceDelay, CancellationToken cancellationToken)
    {
        if (UiPersistenceCallbackScope.IsActive)
            return UiResult<int>.Failure(new("persistence.reentrant", "A persistence callback cannot join an automatic save loop."));
        if (_snapshotSelector is null) throw new InvalidOperationException("Automatic saving requires a snapshot selector.");
        ArgumentOutOfRangeException.ThrowIfLessThan(coalesceDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(coalesceDelay, TimeSpan.FromMilliseconds(uint.MaxValue - 1));
        if (Interlocked.CompareExchange(ref _autoSaveRunning, 1, 0) != 0)
            throw new InvalidOperationException("An automatic save loop is already running.");
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!HasPendingChanges) await _store.WaitForTrackedDirtyAsync(cancellationToken).ConfigureAwait(false);
                if (coalesceDelay > TimeSpan.Zero)
                    await Task.Delay(coalesceDelay, cancellationToken).ConfigureAwait(false);
                while (HasPendingChanges)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var result = await FlushAsync(cancellationToken).ConfigureAwait(false);
                    if (result.Status == UiResultStatus.Cancelled) return UiResult<int>.Cancelled();
                    if (!result.TryGetValue(out var report)) return UiResult<int>.Failure(result.Error!);
                    if (report.Saved.Count == 0 && HasPendingChanges)
                        return UiResult<int>.Failure(new("persistence.no-progress", "No pending write was acknowledged; retry with backoff."));
                    if (HasPendingChanges && _policy.AutomaticBatchDelay > TimeSpan.Zero)
                        await Task.Delay(_policy.AutomaticBatchDelay, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { return UiResult<int>.Cancelled(); }
        catch (ObjectDisposedException) { return UiResult<int>.Failure(new("persistence.closed", "The entity store was closed.")); }
        finally { Volatile.Write(ref _autoSaveRunning, 0); }
    }

    private UiEntitySaveAck<TKey>[]? ValidateAcknowledgements(UiEntityWrite<TKey, TSnapshot>[] writes,
        IReadOnlyList<UiEntitySaveAck<TKey>>? acknowledgements)
    {
        if (acknowledgements is null || acknowledgements.Count > writes.Length) return null;
        var requested = writes.ToDictionary(static write => write.Key, _store.KeyComparer);
        var validated = acknowledgements.ToArray();
        foreach (var acknowledgement in validated)
        {
            if (acknowledgement is null || acknowledgement.Key is null ||
                !requested.Remove(acknowledgement.Key, out var write) ||
                write.DirtyTicket != acknowledgement.DirtyTicket || write.Revision != acknowledgement.Revision) return null;
        }
        return validated;
    }

    private static UiResult<UiEntityFlushReport<TKey>> Failure(string code, string message) =>
        UiResult<UiEntityFlushReport<TKey>>.Failure(new UiError(code, message));
}

/// <summary>Cumulative completed admitted flush observations; duration includes semaphore wait and observers.</summary>
/// <param name="PendingCount">Queued keys, including in-flight snapshots.</param>
/// <param name="Capacity">Maximum queued keys.</param>
/// <param name="FlushAttempts">Completed admitted flush calls, including empty calls.</param>
/// <param name="FailedFlushes">Failed admitted calls.</param>
/// <param name="CancelledFlushes">Cancelled admitted calls.</param>
/// <param name="ConfirmedWrites">Provider-confirmed writes.</param>
/// <param name="SupersededConfirmations">Confirmations that did not clear the current ticket.</param>
/// <param name="CapacityRejections">Enqueue attempts refused because the queue was full.</param>
/// <param name="LastFlushDuration">Elapsed time of the latest completed admitted call.</param>
/// <param name="LastErrorCode">Error code of that call, if any.</param>
public readonly record struct UiEntitySaveUsage(int PendingCount, int Capacity, long FlushAttempts,
    long FailedFlushes, long CancelledFlushes, long ConfirmedWrites, long SupersededConfirmations,
    long CapacityRejections, TimeSpan LastFlushDuration, string? LastErrorCode);
