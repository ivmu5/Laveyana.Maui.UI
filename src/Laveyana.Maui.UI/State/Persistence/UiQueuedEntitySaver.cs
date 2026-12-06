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
    private readonly Dictionary<TKey, UiEntityWrite<TKey, TSnapshot>> _pending;

    /// <summary>Creates a bounded save queue for an entity store and a persistence provider.</summary>
    public UiQueuedEntitySaver(EntityStore<TKey, TEntity> store, IUiEntityPersistenceProvider<TKey, TSnapshot> provider,
        UiEntitySavePolicy? policy = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _policy = policy ?? new();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_policy.Capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_policy.MaximumBatch);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_policy.FlushThreshold);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_policy.FlushThreshold, _policy.Capacity);
        _pending = new(_store.KeyComparer);
    }

    /// <summary>Occurs after a provider confirms a write, on the context executing the flush continuation.</summary>
    public event EventHandler<UiEntitySaved<TKey>>? Saved;

    /// <summary>Gets the number of keys awaiting a save, including writes currently in flight.</summary>
    public int PendingCount { get { lock (_gate) return _pending.Count; } }

    /// <summary>Gets whether the queue has reached the configured scheduling threshold.</summary>
    public bool IsFlushDue => PendingCount >= _policy.FlushThreshold;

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
                if (current.DirtyTicket == write.DirtyTicket) return current.Revision == write.Revision;
            }
            else if (_pending.Count == _policy.Capacity) return false;
            _pending[write.Key] = write;
            return true;
        }
    }

    /// <summary>Flushes one batch. Unacknowledged snapshots and newer dirty tickets stay available for retry.</summary>
    public async Task<UiResult<UiEntityFlushReport<TKey>>> FlushAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return UiResult<UiEntityFlushReport<TKey>>.Cancelled();
        try { await _flush.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return UiResult<UiEntityFlushReport<TKey>>.Cancelled(); }

        IReadOnlyList<UiEntitySaved<TKey>> saved;
        try
        {
            UiEntityWrite<TKey, TSnapshot>[] writes;
            lock (_gate) writes = _pending.Values.Take(_policy.MaximumBatch).ToArray();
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
                    if (_pending.TryGetValue(acknowledgement.Key, out var write) && write.DirtyTicket == acknowledgement.DirtyTicket)
                        _pending.Remove(acknowledgement.Key);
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
