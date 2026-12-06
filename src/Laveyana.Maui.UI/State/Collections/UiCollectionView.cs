using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Laveyana.Maui.UI.State.Generated;

namespace Laveyana.Maui.UI.State.Collections;

/// <summary>Projects an observable collection with independent ordering, filtering, and refresh policy.</summary>
public sealed class UiCollectionView<T> : IReadOnlyList<T>, IList, INotifyCollectionChanged, INotifyPropertyChanged, IDisposable
{
    private readonly UiObservableCollection<T> _source;
    private readonly UiCollectionViewOptions<T> _options;
    private readonly CollectionNotifications<T> _notifications;
    private readonly HashSet<object> _dependencies;
    private readonly Dictionary<UiCollectionEntryId, int> _sourcePositions = new();
    private int[] _visiblePositions = [];
    private long _projectedSourceRevision;
    private IObservableState? _singleDirty;
    private bool _fullRefresh;
    private bool _incrementalEligible;
    private readonly Dictionary<IObservableState, ItemSubscription> _items = new(ReferenceEqualityComparer.Instance);
    private ProjectionEntries<T> _entries = ProjectionEntries<T>.Empty;
    private bool _refreshing;
    private bool _refreshPending;
    private bool _scheduled;
    private bool _disposed;

    /// <summary>Creates a projection and begins observing the source on its owning context.</summary>
    public UiCollectionView(UiObservableCollection<T> source, UiCollectionViewOptions<T>? options = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _options = options ?? new();
        _dependencies = _options.Dependencies?.Capture() ?? [];
        _source.VerifyAccess();
        VerifyCommittedSource();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.DetailLimit);
        if (!Enum.IsDefined(_options.Mode) || !Enum.IsDefined(_options.Notifications))
            throw new ArgumentException("The collection view options contain an invalid mode.", nameof(options));
        if (_options.Mode == UiCollectionViewMode.Deferred && _options.DeferredDispatcher is null)
            throw new ArgumentException("A deferred view requires an owning dispatcher.", nameof(options));
        _notifications = new(this, _options.Notifications);
        var sourceEntries = _source.CopyEntries();
        _entries = ProjectionEntries<T>.FromArray(Project(sourceEntries));
        try
        {
            ResetSubscriptions(sourceEntries);
            Reindex(sourceEntries, _source.Revision, _entries);
        }
        catch
        {
            DisposeSubscriptions();
            throw;
        }
        _source.BatchChanged += OnSourceChanged;
        _source.EmptyBatchEnded += OnEmptyBatchEnded;
    }

    /// <summary>Occurs after a committed projection change.</summary>
    public event NotifyCollectionChangedEventHandler? CollectionChanged
    {
        add { _source.VerifyAccess(); _notifications.CollectionChanged += value; }
        remove { _source.VerifyAccess(); _notifications.CollectionChanged -= value; }
    }

    /// <summary>Occurs when the visible count or an indexed value changes.</summary>
    public event PropertyChangedEventHandler? PropertyChanged
    {
        add { _source.VerifyAccess(); _notifications.PropertyChanged += value; }
        remove { _source.VerifyAccess(); _notifications.PropertyChanged -= value; }
    }

    /// <summary>Occurs once for each committed projection revision.</summary>
    public event EventHandler<UiCollectionChangeSet<T>>? BatchChanged
    {
        add { _source.VerifyAccess(); _notifications.BatchChanged += value; }
        remove { _source.VerifyAccess(); _notifications.BatchChanged -= value; }
    }

    /// <summary>Gets the latest committed view revision.</summary>
    public long Revision { get; private set; }

    /// <summary>Gets whether a source or relevant item change is awaiting a refresh.</summary>
    public bool IsRefreshPending => _refreshPending;

    /// <inheritdoc />
    public int Count => _entries.Count;

    /// <inheritdoc />
    public T this[int index] => _entries[index].Item;

    /// <summary>Gets an item and its source entry identity at the given visible index.</summary>
    public UiCollectionEntry<T> GetEntry(int index) => _entries[index];

    /// <summary>Gets the visible index of an entry, or -1 if it is filtered out or removed.</summary>
    public int IndexOfEntry(UiCollectionEntryId id)
    {
        var entries = _entries;
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].Id == id) return i;
        return -1;
    }

    /// <summary>Captures the current entry order and item references of the view.</summary>
    public IReadOnlyList<UiCollectionEntry<T>> CaptureEntries() => _entries;

    /// <summary>Indexes visible entry identities by key, retaining all occurrences in view order.</summary>
    public ILookup<TKey, UiCollectionEntryId> KeyBy<TKey>(Func<T, TKey> keySelector, IEqualityComparer<TKey>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        return _entries.ToLookup(entry => keySelector(entry.Item), static entry => entry.Id, comparer);
    }

    /// <summary>Refreshes the projection immediately on the owning context.</summary>
    public void Refresh()
    {
        _source.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        VerifyCommittedSource();
        if (_refreshing) throw new InvalidOperationException("The collection view is already refreshing.");
        _fullRefresh = true;
        RefreshPending();
    }

    private void RefreshPending()
    {
        _refreshing = true;
        try
        {
            do
            {
                _refreshPending = false;
                var dirty = _singleDirty;
                bool full = _fullRefresh;
                _singleDirty = null;
                _fullRefresh = false;
                RefreshOnce(full, dirty);
            }
            while (_refreshPending && !_disposed && !_source.IsUpdating && _options.Mode == UiCollectionViewMode.Live);
        }
        finally { _refreshing = false; }
        ScheduleDeferredIfPending();
    }

    /// <summary>Detaches source and item subscriptions. Further updates require a new view.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _source.VerifyAccess();
        _disposed = true;
        _refreshPending = false;
        _singleDirty = null;
        _sourcePositions.Clear();
        _visiblePositions = [];
        _source.BatchChanged -= OnSourceChanged;
        _source.EmptyBatchEnded -= OnEmptyBatchEnded;
        DisposeSubscriptions();
    }

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator() => _entries.Select(static entry => entry.Item).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    bool IList.IsReadOnly => true;
    bool IList.IsFixedSize => true;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;

    object? IList.this[int index]
    {
        get => this[index];
        set => throw ReadOnly();
    }

    int IList.Add(object? value) => throw ReadOnly();
    void IList.Clear() => throw ReadOnly();
    bool IList.Contains(object? value) => ((IList)this).IndexOf(value) >= 0;
    int IList.IndexOf(object? value)
    {
        if (value is not T && !(value is null && default(T) is null)) return -1;
        var entries = _entries;
        for (int i = 0; i < entries.Count; i++)
            if (EqualityComparer<T>.Default.Equals(entries[i].Item, (T)value!)) return i;
        return -1;
    }
    void IList.Insert(int index, object? value) => throw ReadOnly();
    void IList.Remove(object? value) => throw ReadOnly();
    void IList.RemoveAt(int index) => throw ReadOnly();
    void ICollection.CopyTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        var entries = _entries;
        if (array is T[] typed && array.GetType() == typeof(T[]))
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            if (index > typed.Length || entries.Count > typed.Length - index)
                throw new ArgumentException("The destination does not have enough room.", nameof(array));
            for (int i = 0; i < entries.Count; i++) typed[index + i] = entries[i].Item;
        }
        else entries.Select(static entry => entry.Item).ToArray().CopyTo(array, index);
    }

    private static NotSupportedException ReadOnly() => new("Collection views are read-only.");

    private void VerifyCommittedSource()
    {
        if (_source.IsUpdating)
            throw new InvalidOperationException("A view can only read the source after the active update commits.");
    }

    private void RefreshOnce(bool full, IObservableState? dirty)
    {
        ProjectionEntries<T> next;
        IReadOnlyList<UiCollectionChange<T>>? changes;
        try
        {
            if (full || dirty is null || !TryProjectSingle(dirty, out next, out changes))
            {
                long revision = _source.Revision;
                var sourceEntries = _source.CopyEntries();
                var projected = Project(sourceEntries);
                changes = CollectionDiff<T>.Create(_entries, projected, _options.DetailLimit);
                next = changes is { Count: 0 } ? _entries : ProjectionEntries<T>.FromArray(projected);
                Reindex(sourceEntries, revision, next);
            }
        }
        catch
        {
            _refreshPending = true;
            _fullRefresh = true;
            throw;
        }

        if (changes is { Count: 0 }) return;
        int previousCount = Count;
        _entries = next;
        _notifications.Publish(new(checked(++Revision), previousCount, Count, changes));
    }

    private void Reindex(UiCollectionEntry<T>[] entries, long revision, ProjectionEntries<T> projected)
    {
        _projectedSourceRevision = revision;
        _sourcePositions.Clear();
        _incrementalEligible = _dependencies.Count != 0 &&
            _items.Keys.All(static item => item is IGeneratedObservableModel);
        if (!_incrementalEligible) { _visiblePositions = []; return; }

        foreach (var subscription in _items.Values) subscription.SourceIndex = -1;
        for (int i = 0; i < entries.Length; i++)
        {
            _sourcePositions.Add(entries[i].Id, i);
            if (entries[i].Item is IObservableState state && _items.TryGetValue(state, out var subscription))
                subscription.SourceIndex = subscription.SourceIndex == -1 ? i : -2;
        }
        if (_visiblePositions.Length != entries.Length) _visiblePositions = new int[entries.Length];
        Array.Fill(_visiblePositions, -1);
        UpdateVisiblePositions(projected, 0, projected.Count);
    }

    private void UpdateVisiblePositions(ProjectionEntries<T> entries, int start, int end)
    {
        for (int i = start; i < end; i++) _visiblePositions[_sourcePositions[entries[i].Id]] = i;
    }

    private bool TryProjectSingle(IObservableState state, out ProjectionEntries<T> next,
        out IReadOnlyList<UiCollectionChange<T>>? changes)
    {
        next = _entries;
        changes = [];
        if (!_incrementalEligible || _source.Revision != _projectedSourceRevision ||
            !_items.TryGetValue(state, out var subscription) || subscription.Count != 1 ||
            subscription.SourceIndex < 0 || subscription.SourceIndex >= _source.Count)
            return false;

        var entry = _source.GetEntry(subscription.SourceIndex);
        if (!ReferenceEquals(entry.Item, state)) return false;
        int oldIndex = _visiblePositions[subscription.SourceIndex];
        bool include = _options.Filter?.Invoke(entry.Item) ?? true;
        if (!include)
        {
            if (oldIndex < 0) return true;
            next = _entries.RemoveAt(oldIndex);
            changes = CollectionDiff<T>.Single(CollectionDiff<T>.Remove(oldIndex, [entry]));
            _visiblePositions[subscription.SourceIndex] = -1;
            UpdateVisiblePositions(next, oldIndex, next.Count);
            return true;
        }

        // All other entries retain their previous relative order. Search the conceptual
        // array without the changed occurrence, including source order as the stable tie-break.
        int low = 0, high = _entries.Count - (oldIndex >= 0 ? 1 : 0);
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            int actual = oldIndex >= 0 && middle >= oldIndex ? middle + 1 : middle;
            var other = _entries[actual];
            int comparison = _options.Sort?.Compare(other.Item, entry.Item) ?? 0;
            if (comparison == 0)
                comparison = _sourcePositions[other.Id].CompareTo(subscription.SourceIndex);
            if (comparison < 0) low = middle + 1;
            else high = middle;
        }
        int newIndex = low;
        if (oldIndex == newIndex) return true;
        if (oldIndex < 0)
        {
            next = _entries.Insert(newIndex, entry);
            changes = CollectionDiff<T>.Single(CollectionDiff<T>.Add(newIndex, [entry]));
            UpdateVisiblePositions(next, newIndex, next.Count);
            return true;
        }

        next = _entries.Move(oldIndex, newIndex);
        changes = CollectionDiff<T>.Single(CollectionDiff<T>.Move(oldIndex, newIndex, [entry]));
        UpdateVisiblePositions(next, Math.Min(oldIndex, newIndex), Math.Max(oldIndex, newIndex) + 1);
        return true;
    }

    private UiCollectionEntry<T>[] Project(UiCollectionEntry<T>[] entries)
    {
        if (_options.Filter is null && _options.Sort is null) return entries;
        IEnumerable<UiCollectionEntry<T>> query = entries;
        if (_options.Filter is { } filter) query = query.Where(entry => filter(entry.Item));
        if (_options.Sort is { } sort) query = query.OrderBy(static entry => entry.Item, sort);
        return query.ToArray();
    }

    private void OnSourceChanged(object? sender, UiCollectionChangeSet<T> batch)
    {
        if (_disposed) return;
        if (_dependencies.Count > 0)
        {
            if (batch.IsReset) ResetSubscriptions(_source.CopyEntries());
            else ChangeSubscriptions(batch.Changes);
        }
        _fullRefresh = true;
        Invalidate();
    }

    private void ResetSubscriptions(IEnumerable<UiCollectionEntry<T>> entries)
    {
        if (_dependencies.Count == 0) return;
        var desired = new Dictionary<IObservableState, int>(ReferenceEqualityComparer.Instance);
        foreach (var entry in entries)
            if (entry.Item is IObservableState state)
                desired[state] = desired.GetValueOrDefault(state) + 1;

        foreach (var state in _items.Keys.ToArray())
        {
            if (desired.Remove(state, out int count)) _items[state].Count = count;
            else
            {
                _items[state].Handle.Dispose();
                _items.Remove(state);
            }
        }

        foreach (var (state, count) in desired)
            _items.Add(state, new(state.Subscribe(batch => OnItemChanged(state, batch), pendingCapacity: 1), count));
    }

    private void ChangeSubscriptions(IReadOnlyList<UiCollectionChange<T>> changes)
    {
        var counts = new Dictionary<IObservableState, int>(ReferenceEqualityComparer.Instance);
        foreach (var change in changes)
        {
            if (change.Action == NotifyCollectionChangedAction.Move) continue;
            foreach (var old in change.OldEntries)
                if (old.Item is IObservableState state) counts[state] = counts.GetValueOrDefault(state) - 1;
            foreach (var added in change.NewEntries)
                if (added.Item is IObservableState state) counts[state] = counts.GetValueOrDefault(state) + 1;
        }

        foreach (var (state, delta) in counts)
        {
            if (_items.TryGetValue(state, out var subscription))
            {
                subscription.Count += delta;
                if (subscription.Count > 0) continue;
                subscription.Handle.Dispose();
                _items.Remove(state);
            }
            else if (delta > 0)
            {
                _items.Add(state, new(state.Subscribe(batch => OnItemChanged(state, batch), pendingCapacity: 1), delta));
            }
        }
    }

    private void DisposeSubscriptions()
    {
        foreach (var subscription in _items.Values) subscription.Handle.Dispose();
        _items.Clear();
    }

    private void OnItemChanged(IObservableState state, UiStateChangeSet batch)
    {
        _source.VerifyAccess();
        if (_disposed) return;
        bool relevant = batch.IsInvalidation;
        if (!relevant)
        {
            foreach (var change in batch.Changes)
            {
                if (change.Key is not { } key || !_dependencies.Contains(key)) continue;
                relevant = true;
                break;
            }
        }
        if (!relevant) return;

        // Transactions and nested publication may have changed other items whose notification
        // has not arrived yet; a binary search would not be safe in that case.
        if (batch.IsInvalidation || batch.IsTransaction || ObservableStateCore.IsNestedPublication ||
            _refreshing || (_singleDirty is not null && !ReferenceEquals(_singleDirty, state)))
            _fullRefresh = true;
        else _singleDirty = state;
        Invalidate();
    }

    private void Invalidate()
    {
        _refreshPending = true;
        if (_refreshing || _source.IsUpdating) return;
        if (_options.Mode == UiCollectionViewMode.Live)
        {
            RefreshPending();
            return;
        }

        ScheduleDeferredIfPending();
    }

    private void ScheduleDeferredIfPending()
    {
        if (_options.Mode != UiCollectionViewMode.Deferred || !_refreshPending || _scheduled || _disposed || _source.IsUpdating) return;
        _scheduled = true;
        try
        {
            if (!_options.DeferredDispatcher!.TryDispatch(RefreshDeferred)) _scheduled = false;
        }
        catch
        {
            _scheduled = false;
            throw;
        }
    }

    private void RefreshDeferred()
    {
        _source.VerifyAccess();
        _scheduled = false;
        if (!_disposed && _refreshPending && !_source.IsUpdating) RefreshPending();
    }

    private void OnEmptyBatchEnded()
    {
        if (!_disposed && _refreshPending) Invalidate();
    }

    private sealed class ItemSubscription(IUiStateSubscription handle, int count)
    {
        internal IUiStateSubscription Handle { get; } = handle;
        internal int Count { get; set; } = count;
        internal int SourceIndex { get; set; } = -1;
    }
}
