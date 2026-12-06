using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State.Collections;

/// <summary>A single-owner list with stable entry identities, range operations, and committed change sets.</summary>
public sealed class UiObservableCollection<T> : IList<T>, IList, IReadOnlyList<T>, INotifyCollectionChanged, INotifyPropertyChanged
{
    private readonly Guid _identity = Guid.NewGuid();
    private readonly UiStateOwner _owner;
    private readonly int _detailLimit;
    private readonly CollectionNotifications<T> _notifications;
    private List<UiCollectionEntry<T>> _entries;
    private List<UiCollectionChange<T>>? _pending;
    private long _sequence;
    private int _updates;
    private int _initialCount;
    private int _remainingDetails;
    private bool _requiresReset;
    private bool _planning;
    private bool _publishing;
    private bool _transaction;

    /// <summary>Creates a collection and assigns each initial item its own identity.</summary>
    /// <param name="items">The initial items, in source order.</param>
    /// <param name="owner">An optional dispatcher. Otherwise use the current construction owner or creating thread.</param>
    /// <param name="notifications">The supported shape of standard .NET notifications.</param>
    /// <param name="detailLimit">The maximum number of entry changes retained in a detail batch.</param>
    public UiObservableCollection(IEnumerable<T>? items = null, IUiDispatcher? owner = null,
        UiCollectionNotificationMode notifications = UiCollectionNotificationMode.SingleItemOrReset, int detailLimit = 128)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(detailLimit);
        if (!Enum.IsDefined(notifications)) throw new ArgumentOutOfRangeException(nameof(notifications));
        _owner = UiStateOwner.Capture(owner);
        _detailLimit = detailLimit;
        VerifyAccess();
        _notifications = new(this, notifications);
        _entries = items?.Select(NewEntry).ToList() ?? [];
    }

    private UiObservableCollection(UiObservableCollection<T> source)
    {
        _identity = source._identity;
        _owner = source._owner;
        _detailLimit = source._detailLimit;
        _notifications = new(this, UiCollectionNotificationMode.SingleItemOrReset);
        _entries = new(source._entries);
        _sequence = source._sequence;
        Revision = source.Revision;
    }

    /// <summary>Occurs after a committed collection change. MAUI-compatible event shapes are used by default.</summary>
    public event NotifyCollectionChangedEventHandler? CollectionChanged
    {
        add { VerifyAccess(); _notifications.CollectionChanged += value; }
        remove { VerifyAccess(); _notifications.CollectionChanged -= value; }
    }

    /// <summary>Occurs when the count or an indexed value changes.</summary>
    public event PropertyChangedEventHandler? PropertyChanged
    {
        add { VerifyAccess(); _notifications.PropertyChanged += value; }
        remove { VerifyAccess(); _notifications.PropertyChanged -= value; }
    }

    /// <summary>Occurs once for each committed revision with detailed operations or a Reset.</summary>
    public event EventHandler<UiCollectionChangeSet<T>>? BatchChanged
    {
        add { VerifyAccess(); _notifications.BatchChanged += value; }
        remove { VerifyAccess(); _notifications.BatchChanged -= value; }
    }

    /// <summary>Gets the last committed collection revision.</summary>
    public long Revision { get; private set; }

    /// <inheritdoc />
    public int Count => _entries.Count;

    /// <inheritdoc cref="IList{T}.this[int]"/>
    public T this[int index]
    {
        get => _entries[index].Item;
        set
        {
            EnsureCanMutate();
            var previous = _entries[index];
            if (Plan(() => CollectionDiff<T>.SameItem(previous.Item, value))) return;
            var updated = previous with { Item = value };
            _entries[index] = updated;
            Record(Count, NeedsDetail(1) ? CollectionDiff<T>.Replace(index, [previous], [updated]) : null);
        }
    }

    /// <summary>Gets the entry identity and the item at the given index.</summary>
    public UiCollectionEntry<T> GetEntry(int index) => _entries[index];

    /// <summary>Finds an occurrence by its stable identity, returning -1 when it is absent.</summary>
    public int IndexOfEntry(UiCollectionEntryId id) => _entries.FindIndex(entry => entry.Id == id);

    /// <summary>Copies the current entry order and item references on the owning context.</summary>
    public IReadOnlyList<UiCollectionEntry<T>> CaptureEntries() => Array.AsReadOnly(CopyEntries());

    /// <summary>Defers publication until the outermost update scope is disposed.</summary>
    public IDisposable BeginUpdate()
    {
        EnsureCanMutate();
        if (_updates++ == 0)
        {
            _initialCount = Count;
            _remainingDetails = _detailLimit;
            _requiresReset = false;
        }
        return new Update(this);
    }

    /// <inheritdoc />
    public void Add(T item) => Insert(Count, item);

    /// <summary>Appends items as one range.</summary>
    public void AddRange(IEnumerable<T> items) => InsertRange(Count, items);

    /// <inheritdoc />
    public void Insert(int index, T item)
    {
        EnsureCanMutate();
        ValidateInsert(index);
        int before = Count;
        var entry = NewEntry(item);
        _entries.Insert(index, entry);
        Record(before, NeedsDetail(1) ? CollectionDiff<T>.Add(index, [entry]) : null);
    }

    /// <summary>Inserts items in enumeration order and assigns each inserted item a new entry identity.</summary>
    public void InsertRange(int index, IEnumerable<T> items)
    {
        EnsureCanMutate();
        ArgumentNullException.ThrowIfNull(items);
        ValidateInsert(index);
        var added = Plan(() => items.Select(NewEntry).ToArray());
        if (added.Length == 0) return;
        int before = Count;
        _entries.InsertRange(index, added);
        Record(before, NeedsDetail(added.Length) ? CollectionDiff<T>.Add(index, added) : null);
    }

    /// <inheritdoc />
    public bool Remove(T item)
    {
        EnsureCanMutate();
        int index = Plan(() => IndexOf(item));
        if (index < 0) return false;
        RemoveAt(index);
        return true;
    }

    /// <inheritdoc />
    public void RemoveAt(int index) => RemoveRange(index, 1);

    /// <summary>Removes a contiguous range in source order.</summary>
    public void RemoveRange(int index, int count)
    {
        EnsureCanMutate();
        ValidateRange(index, count);
        if (count == 0) return;
        int before = Count;
        var removed = NeedsDetail(count) ? CollectionDiff<T>.Slice(_entries, index, count) : null;
        _entries.RemoveRange(index, count);
        Record(before, removed is null ? null : CollectionDiff<T>.Remove(index, removed));
    }

    /// <summary>Replaces a contiguous range in place, keeping its entry identities.</summary>
    public void ReplaceRange(int index, IEnumerable<T> items)
    {
        EnsureCanMutate();
        ArgumentNullException.ThrowIfNull(items);
        ValidateInsert(index);
        var (previous, next, changed) = Plan(() =>
        {
            var incoming = items.ToArray();
            ValidateRange(index, incoming.Length);
            var original = CollectionDiff<T>.Slice(_entries, index, incoming.Length);
            var updated = new UiCollectionEntry<T>[original.Length];
            bool differs = false;
            for (int i = 0; i < original.Length; i++)
            {
                updated[i] = original[i] with { Item = incoming[i] };
                differs |= !CollectionDiff<T>.SameItem(original[i].Item, incoming[i]);
            }
            return (original, updated, differs);
        });
        if (!changed) return;
        for (int i = 0; i < next.Length; i++) _entries[index + i] = next[i];
        Record(Count, NeedsDetail(next.Length) ? CollectionDiff<T>.Replace(index, previous, next) : null);
    }

    /// <summary>Moves an occurrence to its final index, preserving its entry identity.</summary>
    public void Move(int oldIndex, int newIndex) => MoveRange(oldIndex, 1, newIndex);

    /// <summary>Moves a contiguous range. The destination index is its position after removing the range.</summary>
    public void MoveRange(int oldIndex, int count, int newIndex)
    {
        EnsureCanMutate();
        ValidateRange(oldIndex, count);
        ArgumentOutOfRangeException.ThrowIfNegative(newIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(newIndex, Count - count);
        if (count == 0 || oldIndex == newIndex) return;
        var moved = CollectionDiff<T>.Slice(_entries, oldIndex, count);
        _entries.RemoveRange(oldIndex, count);
        _entries.InsertRange(newIndex, moved);
        Record(Count, NeedsDetail(count) ? CollectionDiff<T>.Move(oldIndex, newIndex, moved) : null);
    }

    /// <inheritdoc />
    public void Clear()
    {
        EnsureCanMutate();
        int before = Count;
        if (before == 0) return;
        _entries.Clear();
        Record(before, (UiCollectionChange<T>?)null);
    }

    /// <summary>Synchronizes items by key. Each repeated key retains existing entries in their prior occurrence order.</summary>
    /// <remarks>A replacement with the same key retains the entry identity and changes the item reference.</remarks>
    public void Synchronize<TKey>(IEnumerable<T> items, Func<T, TKey> keySelector, IEqualityComparer<TKey>? comparer = null)
        where TKey : notnull
    {
        EnsureCanMutate();
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(keySelector);

        var (next, changes) = Plan(() =>
        {
            var matched = MatchEntries(items, keySelector, comparer);
            return (matched, CollectionDiff<T>.Create(_entries, matched, _detailLimit));
        });
        if (changes is { Count: 0 }) return;
        int before = Count;
        _entries = next;
        Record(before, changes);
    }

    /// <inheritdoc />
    public bool Contains(T item) => IndexOf(item) >= 0;

    /// <inheritdoc />
    public int IndexOf(T item) => _entries.FindIndex(entry => EqualityComparer<T>.Default.Equals(entry.Item, item));

    /// <inheritdoc />
    public void CopyTo(T[] array, int arrayIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfNegative(arrayIndex);
        if (arrayIndex > array.Length || Count > array.Length - arrayIndex)
            throw new ArgumentException("The destination does not have enough room.", nameof(array));
        for (int i = 0; i < Count; i++) array[arrayIndex + i] = _entries[i].Item;
    }

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator() => _entries.Select(static entry => entry.Item).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    bool ICollection<T>.IsReadOnly => false;
    bool IList.IsReadOnly => false;
    bool IList.IsFixedSize => false;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;

    object? IList.this[int index]
    {
        get => this[index];
        set => this[index] = RequireCompatible(value);
    }

    int IList.Add(object? value)
    {
        int index = Count;
        Add(RequireCompatible(value));
        return index;
    }

    bool IList.Contains(object? value) => Compatible(value) && Contains((T)value!);
    int IList.IndexOf(object? value) => Compatible(value) ? IndexOf((T)value!) : -1;
    void IList.Insert(int index, object? value) => Insert(index, RequireCompatible(value));
    void IList.Remove(object? value) { if (Compatible(value)) Remove((T)value!); }
    void ICollection.CopyTo(Array array, int index)
    {
        if (array is T[] typed) CopyTo(typed, index);
        else _entries.Select(static entry => entry.Item).ToArray().CopyTo(array, index);
    }

    internal UiCollectionEntry<T>[] CopyEntries()
    {
        VerifyAccess();
        return _entries.ToArray();
    }

    internal bool IsUpdating => _updates > 0;

    internal UiObservableCollection<T> CloneCommitted()
    {
        EnsureCanMutate();
        if (IsUpdating) throw new InvalidOperationException("The collection has an open update.");
        return new(this);
    }

    internal bool TryBeginTransaction(long expectedRevision)
    {
        VerifyAccess();
        if (Revision != expectedRevision || IsUpdating || _planning || _publishing || _transaction) return false;
        _transaction = true;
        return true;
    }

    internal PreparedEdit? PrepareEdit(UiObservableCollection<T> draft)
    {
        var changes = CollectionDiff<T>.Create(_entries, draft._entries, _detailLimit);
        if (changes is { Count: 0 }) return null;
        return new(_entries, _sequence, draft._entries, draft._sequence, new(checked(Revision + 1), Count, draft.Count, changes));
    }

    internal void PreviewEdit(PreparedEdit edit)
    {
        _entries = edit.Entries;
        _sequence = edit.Sequence;
    }

    internal void RollbackEdit(PreparedEdit edit) => (_entries, _sequence) = (edit.Original, edit.OriginalSequence);

    internal void AcceptEdit(PreparedEdit edit) => Revision = edit.Notification.Revision;

    internal void PublishEdit(PreparedEdit edit) => _notifications.Publish(edit.Notification);

    internal void EndTransaction() => _transaction = false;

    internal sealed record PreparedEdit(List<UiCollectionEntry<T>> Original, long OriginalSequence,
        List<UiCollectionEntry<T>> Entries, long Sequence, UiCollectionChangeSet<T> Notification);

    internal event Action? EmptyBatchEnded
    {
        add { VerifyAccess(); _notifications.EmptyBatchEnded += value; }
        remove { VerifyAccess(); _notifications.EmptyBatchEnded -= value; }
    }

    internal void VerifyAccess()
    {
        _owner.VerifyAccess();
    }

    private UiCollectionEntry<T> NewEntry(T item) => new(new UiCollectionEntryId(_identity, checked(++_sequence)), item);

    private bool NeedsDetail(int count) => count <= (_updates == 0 ? _detailLimit : _remainingDetails) && !_requiresReset;

    private static bool Compatible(object? item) => item is T || (item is null && default(T) is null);

    private static T RequireCompatible(object? item) => Compatible(item)
        ? (T)item!
        : throw new ArgumentException($"The value must be assignable to {typeof(T)}.", nameof(item));

    private void ValidateInsert(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Count);
    }

    private void ValidateRange(int index, int count)
    {
        ValidateInsert(index);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Count - index);
    }

    private void EnsureCanMutate()
    {
        VerifyAccess();
        if (_planning || _publishing || _transaction)
            throw new InvalidOperationException("The collection cannot be mutated while planning, publishing or participating in a transaction.");
    }

    private TResult Plan<TResult>(Func<TResult> operation)
    {
        _planning = true;
        try { return operation(); }
        finally { _planning = false; }
    }

    private List<UiCollectionEntry<T>> MatchEntries<TKey>(IEnumerable<T> items, Func<T, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        where TKey : notnull
    {
        // Link previous indices by key so a duplicate consumes the earliest unclaimed occurrence.
        var firstByKey = new Dictionary<TKey, int>(Count, comparer);
        var nextByIndex = new int[Count];
        for (int i = Count - 1; i >= 0; i--)
        {
            TKey key = keySelector(_entries[i].Item);
            nextByIndex[i] = firstByKey.TryGetValue(key, out int first) ? first : -1;
            firstByKey[key] = i;
        }

        var matched = new List<UiCollectionEntry<T>>();
        foreach (T item in items)
        {
            TKey key = keySelector(item);
            if (!firstByKey.TryGetValue(key, out int index))
            {
                matched.Add(NewEntry(item));
                continue;
            }

            matched.Add(_entries[index] with { Item = item });
            int next = nextByIndex[index];
            if (next < 0) firstByKey.Remove(key);
            else firstByKey[key] = next;
        }
        return matched;
    }

    private void Record(int oldCount, UiCollectionChange<T>? change) =>
        Record(oldCount, change is null ? null : CollectionDiff<T>.Single(change));

    private void Record(int oldCount, IReadOnlyList<UiCollectionChange<T>>? changes)
    {
        if (_updates == 0)
        {
            Publish(oldCount, changes);
            return;
        }

        if (_requiresReset) return;
        if (changes is not null)
        {
            foreach (var change in changes)
            {
                _remainingDetails -= Math.Max(change.OldEntries.Count, change.NewEntries.Count);
                if (_remainingDetails < 0) break;
                (_pending ??= []).Add(change);
            }
            if (_remainingDetails >= 0) return;
        }
        _pending = null;
        _requiresReset = true;
    }

    private void EndUpdate()
    {
        if (--_updates != 0) return;
        var changes = _pending;
        bool reset = _requiresReset;
        _pending = null;
        _requiresReset = false;
        if (reset || changes is { Count: > 0 })
        {
            Publish(_initialCount, reset ? null : changes!.AsReadOnly());
            return;
        }

        _publishing = true;
        try { _notifications.CompleteEmptyBatch(); }
        finally { _publishing = false; }
    }

    private void Publish(int oldCount, IReadOnlyList<UiCollectionChange<T>>? changes)
    {
        var batch = new UiCollectionChangeSet<T>(checked(++Revision), oldCount, Count, changes);
        _publishing = true;
        try { _notifications.Publish(batch); }
        finally { _publishing = false; }
    }

    private sealed class Update(UiObservableCollection<T> owner) : IDisposable
    {
        private UiObservableCollection<T>? _owner = owner;

        public void Dispose()
        {
            if (_owner is not { } target) return;
            target.EnsureCanMutate();
            _owner = null;
            target.EndUpdate();
        }
    }
}
