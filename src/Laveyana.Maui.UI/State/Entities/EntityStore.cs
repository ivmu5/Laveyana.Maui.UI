using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.State.Generated;
using Laveyana.Maui.UI.State.Persistence;

namespace Laveyana.Maui.UI.State.Entities;

/// <summary>Maintains one canonical instance per key within a session or other owning scope.</summary>
/// <remarks>
/// The loader must return restorable entities with stable keys. Registry operations are thread-safe.
/// Mutations of entity state use the entity's owning context.
/// </remarks>
public sealed class EntityStore<TKey, TEntity> : IAsyncDisposable where TKey : notnull where TEntity : class
{
    private const int WeakSweepInterval = 16;
    private const int WeakSweepBudget = 64;

    private readonly object _gate = new();
    private readonly Dictionary<TKey, Entry> _registry;
    private readonly LinkedList<Entry> _evictable = new();
    private readonly LinkedList<Entry> _weak = new();
    private readonly HashSet<Flight> _activeLoads = [];
    private readonly AsyncLocal<Flight?> _loading = new();
    private readonly IEqualityComparer<TKey> _comparer;
    private readonly Func<TEntity, TKey> _keySelector;
    private readonly Func<TKey, CancellationToken, ValueTask<TEntity?>>? _loader;
    private readonly TimeProvider _clock;
    private readonly UiLifetime _lifetime;
    private Task? _shutdown;
    private readonly UiEntityClosePolicy _closePolicy;
    private int _dirtyCount;
    private int _activeSaves;
    private readonly int _capacity;
    private readonly bool _trackObservable;
    private readonly LinkedList<Entry> _trackedDirty = new();
    private readonly LinkedList<Entry> _dirtyOrder = new();
    private readonly int _dirtyHighWatermark;
    private TaskCompletionSource? _capacitySignal;
    private TaskCompletionSource? _dirtySignal;
    private readonly double _idleTtl;
    private readonly double _keepAlive;
    private long _lastObservedTime = long.MinValue;
    private long _dirtyTicket;
    private int _strongCount;
    private int _operations;
    private bool _disposed;

    /// <summary>Creates a store for entities implementing <see cref="IUiEntity{TKey}"/>, including generated models.</summary>
    /// <param name="options">The strong retention policy for clean entities.</param>
    /// <param name="loader">The optional source of restorable entities. Without one, registrations remain strongly retained.</param>
    /// <param name="clock">The monotonic time provider used for retention.</param>
    /// <param name="comparer">An optional comparer for stable entity keys.</param>
    public EntityStore(UiEntityStoreOptions? options = null, Func<TKey, CancellationToken, ValueTask<TEntity?>>? loader = null,
        TimeProvider? clock = null, IEqualityComparer<TKey>? comparer = null)
        : this(KeyFromEntityContract, options, loader, clock, comparer)
    {
    }

    /// <summary>Creates a store with a key selector for existing entity models.</summary>
    /// <param name="keySelector">Reads the entity's stable, non-null key.</param>
    /// <param name="options">The strong retention policy for clean entities.</param>
    /// <param name="loader">The optional source of restorable entities. Without one, registrations remain strongly retained.</param>
    /// <param name="clock">The monotonic time provider used for retention.</param>
    /// <param name="comparer">An optional comparer for stable entity keys.</param>
    public static EntityStore<TKey, TEntity> WithKeySelector(Func<TEntity, TKey> keySelector,
        UiEntityStoreOptions? options = null, Func<TKey, CancellationToken, ValueTask<TEntity?>>? loader = null,
        TimeProvider? clock = null, IEqualityComparer<TKey>? comparer = null) =>
        new(keySelector, options, loader, clock, comparer);

    private EntityStore(Func<TEntity, TKey> keySelector, UiEntityStoreOptions? options,
        Func<TKey, CancellationToken, ValueTask<TEntity?>>? loader, TimeProvider? clock, IEqualityComparer<TKey>? comparer)
    {
        _keySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
        _loader = loader;
        _clock = clock ?? TimeProvider.System;
        options ??= new();
        ArgumentOutOfRangeException.ThrowIfNegative(options.StrongCapacity);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.KeepAlive, TimeSpan.Zero);
        if (options.IdleTimeToLive != Timeout.InfiniteTimeSpan)
            ArgumentOutOfRangeException.ThrowIfLessThan(options.IdleTimeToLive, TimeSpan.Zero);
        _capacity = options.StrongCapacity;
        _trackObservable = options.TrackObservableChanges;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.DirtyHighWatermark);
        _dirtyHighWatermark = options.DirtyHighWatermark;
        if (!Enum.IsDefined(options.ClosePolicy)) throw new ArgumentOutOfRangeException(nameof(options));
        _closePolicy = options.ClosePolicy;
        long frequency = _clock.TimestampFrequency;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequency);
        _keepAlive = options.KeepAlive.TotalSeconds * frequency;
        _idleTtl = options.IdleTimeToLive == Timeout.InfiniteTimeSpan ? double.PositiveInfinity : options.IdleTimeToLive.TotalSeconds * frequency;
        _comparer = comparer ?? EqualityComparer<TKey>.Default;
        _registry = new(_comparer);
        _lifetime = new();
    }

    /// <summary>Gets the number of entries, including weak identities awaiting cleanup and pending loads.</summary>
    public int RegistryCount { get { lock (_gate) return _registry.Count; } }

    /// <summary>Gets the number of strongly retained entities.</summary>
    public int StrongCount { get { lock (_gate) return _strongCount; } }

    /// <summary>Gets the total number of dirty canonical entities, including manual tickets.</summary>
    public int DirtyCount { get { lock (_gate) return _dirtyCount; } }

    /// <summary>Gets the number of admitted save operations, including waiting flushes.</summary>
    public int ActiveSaveCount { get { lock (_gate) return _activeSaves; } }

    /// <summary>Gets whether shutdown has been accepted.</summary>
    public bool IsClosed { get { lock (_gate) return _disposed; } }

    internal bool TryBeginSave()
    {
        lock (_gate)
        {
            if (_disposed) return false;
            _activeSaves++;
            return true;
        }
    }

    internal void EndSave()
    {
        lock (_gate) _activeSaves--;
    }

    private void SetDirtyTicket(Entry entry, long ticket)
    {
        if (entry.DirtyTicket == 0 && ticket != 0)
        {
            _dirtyCount++;
            entry.DirtySince = Stopwatch.GetTimestamp();
            entry.DirtyPosition = _dirtyOrder.AddLast(entry);
        }
        else if (entry.DirtyTicket != 0 && ticket == 0)
        {
            _dirtyCount--;
            _dirtyOrder.Remove(entry.DirtyPosition!);
            entry.DirtyPosition = null;
            if (_dirtyCount < _dirtyHighWatermark)
            {
                _capacitySignal?.TrySetResult();
                _capacitySignal = null;
            }
        }
        entry.DirtyTicket = ticket;
    }

    /// <summary>Samples unsaved workload and oldest continuous dirty age without scanning the registry.</summary>
    public UiEntityDirtyUsage GetDirtyUsage()
    {
        lock (_gate)
        {
            var age = _dirtyOrder.First is { } first
                ? Stopwatch.GetElapsedTime(first.Value.DirtySince) : TimeSpan.Zero;
            return new(_dirtyCount, _trackedDirty.Count, _dirtyHighWatermark, _activeSaves, age);
        }
    }

    /// <summary>Waits until the dirty count is below the configured soft watermark.</summary>
    /// <remarks>Call before producing bounded chunks, outside model updates and resource leases.
    /// This is cooperative backpressure, not a reservation or hard quota. Closing the store wakes waiters.</remarks>
    public async Task WaitForDirtyCapacityAsync(CancellationToken cancellationToken = default)
    {
        if (UiPersistenceCallbackScope.IsActive)
            throw new InvalidOperationException("A persistence callback cannot wait for dirty capacity.");
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task wait;
            lock (_gate)
            {
                EnsureActive();
                if (_dirtyCount < _dirtyHighWatermark) return;
                _capacitySignal ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                wait = _capacitySignal.Task;
            }
            await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal IEqualityComparer<TKey> KeyComparer => _comparer;
    internal bool TracksObservableChanges => _trackObservable;

    /// <summary>Gets the number of automatically tracked dirty entities, including those outside the bounded save queue.</summary>
    public int TrackedDirtyCount { get { lock (_gate) return _trackedDirty.Count; } }

    /// <summary>Registers a local entity or returns the canonical entity already associated with its key.</summary>
    /// <remarks>New registrations are dirty by default. Pass false when the instance can be restored by the loader.</remarks>
    public TEntity Register(TEntity entity, bool isDirty = true)
    {
        ArgumentNullException.ThrowIfNull(entity);
        TKey key = GetKey(entity);
        var trackedCore = PrepareTracking(entity);
        long sample = _clock.GetTimestamp();
        lock (_gate)
        {
            EnsureActive();
            long now = ObserveTime(sample);
            if (!_registry.TryGetValue(key, out var entry))
            {
                entry = new(key);
                _registry.Add(key, entry);
            }
            if (entry.TryGetTarget(out var existing))
            {
                Retain(entry, existing, now);
                Maintain(now);
                return existing;
            }

            SetInstance(entry, entity, isDirty ? checked(++_dirtyTicket) : 0, now, trackedCore);
            entry.Load?.Result.TrySetResult(entity);
            entry.Load = null;
            Maintain(now);
            return entity;
        }
    }

    /// <summary>Gets the existing canonical instance without invoking the loader.</summary>
    public bool TryGet(TKey key, [NotNullWhen(true)] out TEntity? entity)
    {
        ArgumentNullException.ThrowIfNull(key);
        long sample = _clock.GetTimestamp();
        lock (_gate)
        {
            EnsureActive();
            long now = ObserveTime(sample);
            if (!TryFind(key, out var entry, out entity)) return false;
            Retain(entry, entity, now);
            Maintain(now);
            return true;
        }
    }

    /// <summary>Gets or loads the canonical instance. Concurrent requests for a missing key share one load.</summary>
    /// <remarks>The input token cancels only this wait. The owning store cancels the shared loader on disposal.</remarks>
    public ValueTask<TEntity?> GetAsync(TKey key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        long sample = _clock.GetTimestamp();
        Flight flight;
        Flight? requiring = _loading.Value;
        bool start = false;
        Entry? missing;
        lock (_gate)
        {
            EnsureActive();
            long now = ObserveTime(sample);
            if (TryFind(key, out var entry, out var entity))
            {
                Retain(entry, entity, now);
                Maintain(now);
                return ValueTask.FromResult<TEntity?>(entity);
            }
            if (_loader is null) return ValueTask.FromResult<TEntity?>(null);

            if (!_registry.TryGetValue(key, out missing))
            {
                missing = new(key);
                _registry.Add(key, missing);
            }
            if (missing.Load is { } pending)
            {
                flight = pending;
            }
            else
            {
                flight = new();
                missing.Load = flight;
                _activeLoads.Add(flight);
                start = true;
            }
            if (requiring is not null) AddLoadDependency(requiring, flight);
            Maintain(now);
        }

        if (start) _ = LoadAsync(missing, flight);
        return new(requiring is null
            ? flight.Result.Task.WaitAsync(cancellationToken)
            : WaitForDependencyAsync(requiring, flight, cancellationToken));
    }

    /// <summary>Leases an existing entity without invoking the loader.</summary>
    public bool TryAcquire(TKey key, [NotNullWhen(true)] out EntityLease<TEntity>? lease)
    {
        ArgumentNullException.ThrowIfNull(key);
        long sample = _clock.GetTimestamp();
        lock (_gate)
        {
            EnsureActive();
            long now = ObserveTime(sample);
            if (!TryFind(key, out var entry, out var entity))
            {
                lease = null;
                return false;
            }
            lease = Rent(entry, entity, now);
            return true;
        }
    }

    /// <summary>Gets or loads a canonical instance and leases it until the returned handle is disposed.</summary>
    public async ValueTask<EntityLease<TEntity>?> AcquireAsync(TKey key, CancellationToken cancellationToken = default)
    {
        var entity = await GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (entity is null) return null;
        cancellationToken.ThrowIfCancellationRequested();
        long sample = _clock.GetTimestamp();
        lock (_gate)
        {
            EnsureActive();
            return Rent(_registry[key], entity, ObserveTime(sample));
        }
    }

    /// <summary>Protects the canonical entity from eviction and returns a ticket for confirming its save.</summary>
    /// <exception cref="KeyNotFoundException">There is no live entity with the specified key.</exception>
    public long MarkDirty(TKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        long sample = _clock.GetTimestamp();
        lock (_gate)
        {
            EnsureActive();
            if (!TryFind(key, out var entry, out var entity)) throw new KeyNotFoundException();
            SetDirtyTicket(entry, checked(++_dirtyTicket));
            if (entry.TrackedCore is { } tracked && tracked.TryGetTarget(out var core))
            {
                entry.TrackedSnapshot = core.CaptureSnapshot();
                entry.TrackedRevision = entry.TrackedSnapshot.Revision;
                SignalDirty(entry);
            }
            long now = ObserveTime(sample);
            Retain(entry, entity, now);
            Maintain(now);
            return entry.DirtyTicket;
        }
    }

    /// <summary>Reads the current save ticket of a dirty canonical entity.</summary>
    public bool TryGetDirtyTicket(TKey key, out long ticket)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            EnsureActive();
            ticket = _registry.TryGetValue(key, out var entry) ? entry.DirtyTicket : 0;
            return ticket > 0;
        }
    }

    /// <summary>Clears the dirty flag only if the confirmed ticket is still current for the entity.</summary>
    /// <remarks>If the retention clock fails, the acknowledgement uses the last observed timestamp.</remarks>
    public bool MarkSaved(TKey key, long ticket)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticket);
        long sample = SampleRetentionTime();
        lock (_gate)
        {
            EnsureActive();
            if (!_registry.TryGetValue(key, out var entry) || entry.DirtyTicket != ticket) return false;
            SetDirtyTicket(entry, 0);
            if (entry.TrackedPosition is { } position)
            {
                _trackedDirty.Remove(position);
                entry.TrackedPosition = null;
            }
            entry.TrackedSnapshot = null;
            long now = ObserveTime(sample);
            Retain(entry, entry.Strong!, now);
            Maintain(now);
            return true;
        }
    }

    /// <summary>Releases strong retention of a clean, unleased, restorable entry after its keep-alive period.</summary>
    /// <remarks>A live external reference still identifies the canonical instance.</remarks>
    public bool TryEvict(TKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        long sample = _clock.GetTimestamp();
        lock (_gate)
        {
            EnsureActive();
            long now = ObserveTime(sample);
            if (!_registry.TryGetValue(key, out var entry) || entry.Position?.List != _evictable ||
                Age(entry, now) < _keepAlive) return false;
            Demote(entry);
            return true;
        }
    }

    /// <summary>Trims expired or excess strong entries and removes collected weak entries.</summary>
    public void Prune()
    {
        long sample = _clock.GetTimestamp();
        lock (_gate)
        {
            EnsureActive();
            TrimStrong(ObserveTime(sample));
            SweepWeak(int.MaxValue);
        }
    }

    /// <summary>Closes using the configured policy. By default unsaved data prevents shutdown.</summary>
    /// <remarks>Stop model producers and join save loops before closing. A rejected close does not
    /// start cancellation or clear the registry, and may be retried. Close before disposing the containing DI scope.</remarks>
    public ValueTask DisposeAsync() => CloseAsync(_closePolicy);

    /// <summary>Closes with an explicit data retention decision and joins shared loaders.</summary>
    /// <exception cref="InvalidOperationException">A save is active, dirty entities remain under RequireClean,
    /// or the caller is inside a persistence or owning loader callback.</exception>
    public ValueTask CloseAsync(UiEntityClosePolicy policy = UiEntityClosePolicy.RequireClean) =>
        BeginClose(policy, rejectAlreadyClosed: false);

    // A drain must not report success by joining an earlier explicit discard.
    internal ValueTask CloseAfterDrainAsync() => BeginClose(UiEntityClosePolicy.RequireClean, rejectAlreadyClosed: true);

    private ValueTask BeginClose(UiEntityClosePolicy policy, bool rejectAlreadyClosed)
    {
        if (!Enum.IsDefined(policy)) throw new ArgumentOutOfRangeException(nameof(policy));
        if (UiPersistenceCallbackScope.IsActive || _loading.Value is { } flight && !flight.Finished.Task.IsCompleted)
            throw new InvalidOperationException("A persistence or entity loader callback cannot join store shutdown.");

        TaskCompletionSource completion;
        lock (_gate)
        {
            if (_shutdown is not null)
            {
                if (rejectAlreadyClosed) throw new InvalidOperationException("The entity store was already closed by another owner.");
                return new(_shutdown);
            }
            if (_activeSaves != 0)
                throw new InvalidOperationException("Join active save operations before closing the entity store.");
            if (policy == UiEntityClosePolicy.RequireClean && _dirtyCount != 0)
                throw new InvalidOperationException($"The entity store still has {_dirtyCount} unsaved entities.");
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdown = completion.Task;
            _disposed = true;
        }

        _ = CompleteShutdownAsync(completion);
        return new(completion.Task);
    }

    private async Task CompleteShutdownAsync(TaskCompletionSource completion)
    {
        using var callback = UiPersistenceCallbackScope.Enter();
        try
        {
            await StopAsync().ConfigureAwait(false);
            completion.TrySetResult();
        }
        catch (Exception failure)
        {
            completion.TrySetException(failure);
            _ = completion.Task.Exception;
        }
    }

    private static TKey KeyFromEntityContract(TEntity entity) => entity is IUiEntity<TKey> keyed
        ? keyed.EntityKey
        : throw new ArgumentException("Supply an explicit key selector for entities that do not implement IUiEntity<TKey>.", nameof(entity));

    private TKey GetKey(TEntity entity)
    {
        TKey key = _keySelector(entity);
        ArgumentNullException.ThrowIfNull(key);
        return key;
    }

    private void EnsureActive() => ObjectDisposedException.ThrowIf(_disposed, this);

    private bool TryFind(TKey key, [NotNullWhen(true)] out Entry? entry, [NotNullWhen(true)] out TEntity? entity)
    {
        entity = null;
        if (!_registry.TryGetValue(key, out entry)) return false;
        if (entry.TryGetTarget(out entity)) return true;
        if (entry.Load is null)
        {
            Unlink(entry);
            _registry.Remove(key);
        }
        entry = null;
        return false;
    }

    private ObservableStateCore? PrepareTracking(TEntity entity)
    {
        if (!_trackObservable) return null;
        if (entity is not IGeneratedObservableModel generated)
            throw new ArgumentException("Automatic persistence tracking requires a generated observable model.", nameof(entity));
        // Initialization, if needed, must run on the model owner, never under the store lock.
        return generated.GeneratedState.TransactionCore;
    }

    private void SetInstance(Entry entry, TEntity entity, long dirtyTicket, long now, ObservableStateCore? core)
    {
        entry.Weak = new(entity);
        SetDirtyTicket(entry, dirtyTicket);
        if (core is not null)
        {
            var initial = core.CaptureSnapshot();
            entry.TrackedRevision = initial.Revision;
            entry.TrackedCore = new(core);
            var weakStore = new WeakReference<EntityStore<TKey, TEntity>>(this);
            // Capture only the weak store and registry entry, not a second strong entity reference.
            entry.CommitObserver = change =>
            {
                if (weakStore.TryGetTarget(out var store)) store.TrackCommit(entry, change.Snapshot);
            };
            core.PersistentCommitted += entry.CommitObserver;
            // A commit racing registration is conservatively treated as dirty.
            var latest = core.CaptureSnapshot();
            if (latest.Revision != initial.Revision)
            {
                entry.TrackedRevision = latest.Revision;
                SetDirtyTicket(entry, checked(++_dirtyTicket));
            }
            if (entry.DirtyTicket != 0)
            {
                entry.TrackedSnapshot = latest;
                SignalDirty(entry);
            }
        }
        Retain(entry, entity, now);
    }

    private void TrackCommit(Entry entry, UiStateSnapshot snapshot)
    {
        lock (_gate)
        {
            if (_disposed || !entry.TryGetTarget(out var entity) ||
                snapshot.Revision <= entry.TrackedRevision) return;
            entry.TrackedRevision = snapshot.Revision;
            entry.TrackedSnapshot = snapshot;
            SetDirtyTicket(entry, checked(++_dirtyTicket));
            // No clock, user callbacks or queue locks on the model's commit path.
            Retain(entry, entity, _lastObservedTime);
            SignalDirty(entry);
        }
    }

    private void SignalDirty(Entry entry)
    {
        entry.TrackedPosition ??= _trackedDirty.AddLast(entry);
        _dirtySignal?.TrySetResult();
        _dirtySignal = null;
    }

    internal sealed record TrackedWrite(TKey Key, long Ticket, UiStateSnapshot Snapshot);

    internal TrackedWrite[] CaptureTrackedDirty(int maximum)
    {
        lock (_gate)
        {
            EnsureActive();
            return _trackedDirty.Take(maximum)
                .Select(static entry => new TrackedWrite(entry.Key, entry.DirtyTicket, entry.TrackedSnapshot!)).ToArray();
        }
    }

    internal TrackedWrite? CaptureTrackedDirty(TKey key)
    {
        lock (_gate)
        {
            EnsureActive();
            return _registry.TryGetValue(key, out var entry) && entry.TrackedPosition is not null
                ? new(entry.Key, entry.DirtyTicket, entry.TrackedSnapshot!) : null;
        }
    }

    // Retry order is separate from the age of continuously unsaved data.
    internal void RotateTrackedDirty(TKey key)
    {
        lock (_gate)
        {
            if (_registry.TryGetValue(key, out var entry) && entry.TrackedPosition is { } position)
            {
                _trackedDirty.Remove(position);
                _trackedDirty.AddLast(position);
            }
        }
    }

    internal Task WaitForTrackedDirtyAsync(CancellationToken token)
    {
        lock (_gate)
        {
            EnsureActive();
            if (_trackedDirty.Count != 0) return Task.CompletedTask;
            _dirtySignal ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _dirtySignal.Task.WaitAsync(token);
        }
    }

    private void Retain(Entry entry, TEntity entity, long now)
    {
        if (entry.Strong is null)
        {
            entry.Strong = entity;
            _strongCount++;
        }
        entry.LastAccess = now;
        if (_loader is not null && entry.DirtyTicket == 0 && entry.Leases == 0) Link(entry, _evictable);
        else Unlink(entry);
    }

    private EntityLease<TEntity> Rent(Entry entry, TEntity entity, long now)
    {
        var lease = new EntityLease<TEntity>(entity, () => Release(entry));
        entry.Leases = checked(entry.Leases + 1);
        Retain(entry, entity, now);
        Maintain(now);
        return lease;
    }

    private void Release(Entry entry)
    {
        long sample = SampleRetentionTime();
        lock (_gate)
        {
            if (_disposed) return;
            entry.Leases--;
            long now = ObserveTime(sample);
            Retain(entry, entry.Strong!, now);
            Maintain(now);
        }
    }

    private long SampleRetentionTime()
    {
        try { return _clock.GetTimestamp(); }
        catch (Exception) { return long.MinValue; } // ObserveTime keeps the last successful sample.
    }

    private long ObserveTime(long sample) => _lastObservedTime = Math.Max(sample, _lastObservedTime);

    private static double Age(Entry entry, long time) => unchecked((ulong)(time - entry.LastAccess));

    private void Maintain(long now)
    {
        TrimStrong(now);
        if (++_operations != WeakSweepInterval) return;
        _operations = 0;
        SweepWeak(WeakSweepBudget);
    }

    private void TrimStrong(long now)
    {
        while (_evictable.First is { Value: var oldest })
        {
            double age = Age(oldest, now);
            if (age < _keepAlive || (_strongCount <= _capacity && age < _idleTtl)) break;
            Demote(oldest);
        }
    }

    private void Demote(Entry entry)
    {
        entry.Strong = null;
        _strongCount--;
        Link(entry, _weak);
    }

    private static void Link(Entry entry, LinkedList<Entry> list)
    {
        var position = entry.Position ??= new(entry);
        position.List?.Remove(position);
        list.AddLast(position);
    }

    private static void Unlink(Entry entry)
    {
        if (entry.Position is { } position) position.List?.Remove(position);
    }

    private void SweepWeak(int budget)
    {
        int count = Math.Min(budget, _weak.Count);
        for (int i = 0; i < count; i++)
        {
            var entry = _weak.First!.Value;
            if (entry.TryGetTarget(out _)) Link(entry, _weak);
            else
            {
                Unlink(entry);
                _registry.Remove(entry.Key);
            }
        }
    }

    private static void AddLoadDependency(Flight requiring, Flight required)
    {
        var toVisit = new Stack<Flight>();
        var visited = new HashSet<Flight>();
        toVisit.Push(required);
        while (toVisit.TryPop(out var proposed))
        {
            if (ReferenceEquals(proposed, requiring))
                throw new InvalidOperationException("Entity loads cannot form a dependency cycle.");
            if (!visited.Add(proposed) || proposed.Dependencies is not { } dependencies) continue;
            foreach (var child in dependencies.Keys)
                if (!child.Result.Task.IsCompleted) toVisit.Push(child);
        }

        var awaiting = requiring.Dependencies ??= [];
        awaiting[required] = awaiting.GetValueOrDefault(required) + 1;
    }

    private async Task<TEntity?> WaitForDependencyAsync(Flight requiring, Flight required, CancellationToken cancellationToken)
    {
        try { return await required.Result.Task.WaitAsync(cancellationToken).ConfigureAwait(false); }
        finally
        {
            lock (_gate)
            {
                var awaiting = requiring.Dependencies!;
                if (awaiting[required] == 1) awaiting.Remove(required);
                else awaiting[required]--;
            }
        }
    }

    private async Task LoadAsync(Entry entry, Flight flight)
    {
        var previous = _loading.Value;
        _loading.Value = flight;
        try
        {
            var token = _lifetime.Stopping;
            token.ThrowIfCancellationRequested();
            var instance = await _loader!(entry.Key, token).ConfigureAwait(false);
            if (instance is not null && !_comparer.Equals(entry.Key, GetKey(instance)))
                throw new InvalidOperationException("The loader returned an entity with a different key.");
            var trackedCore = instance is null ? null : PrepareTracking(instance);
            long sample = _clock.GetTimestamp();
            lock (_gate)
            {
                if (_disposed || entry.Load != flight) return;
                long now = ObserveTime(sample);
                if (instance is null) _registry.Remove(entry.Key);
                else SetInstance(entry, instance, 0, now, trackedCore);
                entry.Load = null;
                flight.Result.TrySetResult(instance);
                Maintain(now);
            }
        }
        catch (Exception failure)
        {
            lock (_gate)
            {
                if (_disposed || entry.Load != flight) return;
                entry.Load = null;
                _registry.Remove(entry.Key);
                if (failure is OperationCanceledException canceled) flight.Result.TrySetCanceled(canceled.CancellationToken);
                else
                {
                    flight.Result.TrySetException(failure);
                    // Observes the shared task even if all individual waiters have canceled.
                    _ = flight.Result.Task.Exception;
                }
            }
        }
        finally
        {
            _loading.Value = previous;
            lock (_gate)
            {
                _activeLoads.Remove(flight);
                flight.Finished.TrySetResult();
            }
        }
    }

    private async Task StopAsync()
    {
        Flight[] active;
        lock (_gate)
        {
            active = _activeLoads.ToArray();
            foreach (var entry in _registry.Values)
                if (entry.TrackedCore is { } weak && weak.TryGetTarget(out var core))
                    core.PersistentCommitted -= entry.CommitObserver;
            _trackedDirty.Clear();
            _dirtyOrder.Clear();
            _capacitySignal?.TrySetResult();
            _capacitySignal = null;
            _dirtySignal?.TrySetResult();
            _dirtySignal = null;
            _registry.Clear();
            _evictable.Clear();
            _weak.Clear();
            _strongCount = 0;
            _dirtyCount = 0;
        }

        var cancellation = _lifetime.DisposeAsync();
        foreach (var flight in active) flight.Result.TrySetCanceled(_lifetime.Stopping);
        try { await cancellation.ConfigureAwait(false); }
        finally { await Task.WhenAll(active.Select(static flight => flight.Finished.Task)).ConfigureAwait(false); }
    }

    private sealed class Entry(TKey key)
    {
        internal TKey Key { get; } = key;
        internal TEntity? Strong;
        internal WeakReference<TEntity>? Weak;
        internal Flight? Load;
        internal LinkedListNode<Entry>? Position;
        internal int Leases;
        internal long LastAccess;
        internal long DirtyTicket;
        internal long DirtySince;
        internal LinkedListNode<Entry>? DirtyPosition;
        internal LinkedListNode<Entry>? TrackedPosition;
        internal long TrackedRevision;
        internal UiStateSnapshot? TrackedSnapshot;
        internal WeakReference<ObservableStateCore>? TrackedCore;
        internal Action<UiStateChangeSet>? CommitObserver;

        internal bool TryGetTarget([NotNullWhen(true)] out TEntity? entity)
        {
            entity = Strong;
            return entity is not null || (Weak is not null && Weak.TryGetTarget(out entity));
        }
    }

    private sealed class Flight
    {
        internal TaskCompletionSource<TEntity?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Dictionary<Flight, int>? Dependencies;
    }
}
