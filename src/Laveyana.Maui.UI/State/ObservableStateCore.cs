using System.Collections.Immutable;
using System.ComponentModel;
using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State;

internal sealed class ObservableStateCore : IObservableState
{
    [ThreadStatic] private static int _publicationDepth;
    private static readonly PropertyChangedEventArgs InvalidationEvent = new(null);
    internal static bool IsNestedPublication => _publicationDepth > 1;

    private readonly object _sender;
    private readonly UiStateOwner _owner;
    private PropertyChangedEventHandler? _propertyChanged;
    private readonly Dictionary<string, ObservableProperty> _properties = new(StringComparer.Ordinal);
    private readonly List<ObservableProperty> _computed = new();
    private readonly HashSet<object> _persistentKeys = new();
    // Internal persistence observers are thread-safe to attach/detach and never invoke application code.
    internal event Action<UiStateChangeSet>? PersistentCommitted;
    private readonly Dictionary<ObservableProperty, OriginalValue> _original = new();
    private readonly List<WeakReference<ObservableSubscription>> _subscriptions = new();
    private readonly Queue<UiStateChangeSet> _publications = new();
    private UiStateSnapshot _snapshot = new(0, ImmutableDictionary<object, object?>.Empty);
    private int _updates;
    private bool _ready;
    private bool _evaluating;
    private bool _publishing;
    private bool _transaction;
    private bool _transactionWriting;
    private bool _restoring;

    internal ObservableStateCore(object? sender = null, IUiDispatcher? owner = null) =>
        (_sender, _owner) = (sender ?? this, UiStateOwner.Capture(owner));

    internal object Sender => _sender;

    public event PropertyChangedEventHandler? PropertyChanged
    {
        add { VerifyAccess(); _propertyChanged += value; }
        remove { VerifyAccess(); _propertyChanged -= value; }
    }

    public long Revision => CaptureSnapshot().Revision;

    public UiStateSnapshot CaptureSnapshot() => Volatile.Read(ref _snapshot);

    internal ObservableProperty<T> Register<T>(UiKey<T> key, T initialValue, Action<object, T>? write = null)
    {
        EnsureCanRegister();
        ArgumentNullException.ThrowIfNull(key);
        var property = new ObservableProperty<T>(this, key, initialValue, null, [], write);
        _properties.Add(key.Name, property);
        _persistentKeys.Add(key);
        return property;
    }

    internal ObservableProperty<T> RegisterComputed<T>(UiKey<T> key, Func<T> evaluate, params ObservableProperty[] dependencies)
    {
        EnsureCanRegister();
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(evaluate);
        ArgumentNullException.ThrowIfNull(dependencies);
        if (dependencies.Any(property => property is null || !_properties.TryGetValue(property.Name, out var registered) ||
                                        !ReferenceEquals(property, registered)))
            throw new ArgumentException("Computed properties can depend on previously registered properties of this state.", nameof(dependencies));

        // Registration order is a topological order because dependencies already exist.
        var property = new ObservableProperty<T>(this, key, default!, evaluate, dependencies.Distinct().ToArray());
        _properties.Add(key.Name, property);
        _computed.Add(property);
        return property;
    }

    internal void ExcludeFromPersistence<T>(UiKey<T> key)
    {
        EnsureCanRegister();
        _persistentKeys.Remove(key);
    }

    internal void Seal()
    {
        EnsureCanRegister();
        _evaluating = true;
        try
        {
            foreach (var computed in _computed) computed.Recompute(trackChange: false);
            var values = _properties.Values.ToImmutableDictionary(static property => property.Key, static property => property.BoxedValue);
            Volatile.Write(ref _snapshot, new UiStateSnapshot(0, values));
            _ready = true;
        }
        finally { _evaluating = false; }
    }

    internal bool Set<T>(ObservableProperty<T> property, T value)
    {
        EnsureCanWrite();
        ArgumentNullException.ThrowIfNull(property);
        if (!ReferenceEquals(property.Owner, this) || property.IsComputed)
            throw new ArgumentException("Only source properties of this state can be assigned.", nameof(property));
        if (!Assign(property, value)) return false;
        if (_updates == 0 && !_transaction) Commit();
        return true;
    }

    internal ObservableProperty ResolveProperty(string name) => _properties[name];

    internal T ReadComputed<T>(UiKey<T> key)
    {
        VerifyAccess();
        return ResolveProperty(key).Value;
    }

    internal void SetGenerated<T>(UiKey<T> key, ref T backingField, T value)
    {
        EnsureCanWrite();
        var property = ResolveProperty(key);
        if (_restoring)
        {
            property.Value = value;
            backingField = value;
            return;
        }
        // An init-only accessor has no generated rollback writer. Its immediate assignment
        // can be restored by ref, but it cannot participate in a deferred batch.
        if (_updates != 0 && !property.IsTransactionWritable &&
            !EqualityComparer<T>.Default.Equals(property.Value, value))
            throw new InvalidOperationException("An init-only observable property cannot be changed in a batch.");
        T previous = backingField;
        if (!Assign(property, value)) return;
        backingField = value;
        if (_updates == 0 && !_transaction)
        {
            UiStateChangeSet? notification;
            try { notification = PlanStandaloneCommit(); }
            catch { backingField = previous; throw; }
            CompleteCommit(notification);
        }
    }

    private ObservableProperty<T> ResolveProperty<T>(UiKey<T> key) =>
        _properties.TryGetValue(key.Name, out var property) && property is ObservableProperty<T> typed && key.Equals(typed.Key)
            ? typed
            : throw new ArgumentException("The generated property key does not belong to this state.", nameof(key));

    internal bool Assign<T>(ObservableProperty<T> property, T value)
    {
        if (EqualityComparer<T>.Default.Equals(property.Value, value)) return false;
        if (!_original.ContainsKey(property)) _original.Add(property, property.CaptureOriginal());
        property.Value = value;
        return true;
    }

    public IDisposable BeginUpdate()
    {
        EnsureCanMutate();
        if (_transaction) throw new InvalidOperationException("The state is participating in a transaction.");
        _updates++;
        return new Update(this);
    }

    public IUiStateSubscription Subscribe(Action<UiStateChangeSet> observer, int pendingCapacity = 32)
    {
        EnsureCanMutate();
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pendingCapacity);
        var subscription = new ObservableSubscription(this, observer, pendingCapacity);
        _subscriptions.RemoveAll(static reference => !reference.TryGetTarget(out _));
        _subscriptions.Add(new(subscription));
        return subscription;
    }

    internal void VerifyAccess()
    {
        _owner.VerifyAccess();
    }

    internal void Remove(ObservableSubscription subscription) =>
        _subscriptions.RemoveAll(reference => !reference.TryGetTarget(out var target) || ReferenceEquals(target, subscription));

    private void EnsureCanRegister()
    {
        VerifyAccess();
        if (_ready || _evaluating) throw new InvalidOperationException("The state registration is closed.");
    }

    private void EnsureCanMutate()
    {
        VerifyAccess();
        if (!_ready || _evaluating) throw new InvalidOperationException("The state is initializing or evaluating a property.");
    }

    private void EnsureCanWrite()
    {
        EnsureCanMutate();
        if (_transaction && !_transactionWriting) throw new InvalidOperationException("The state is participating in a transaction.");
    }

    internal ObservableProperty<T> TransactionProperty<T>(UiKey<T> key)
    {
        VerifyAccess();
        var property = ResolveProperty(key);
        if (!property.IsTransactionWritable)
            throw new ArgumentException("Only generated properties with a set accessor can be staged.", nameof(key));
        return property;
    }

    internal bool TryBeginTransaction(long expectedRevision)
    {
        VerifyAccess();
        if (Revision != expectedRevision || !_ready || _evaluating || _transaction || _publishing || _updates != 0 || _original.Count != 0)
            return false;
        _transaction = true;
        return true;
    }

    internal void WriteTransaction<T>(ObservableProperty<T> property, T value)
    {
        _transactionWriting = true;
        try { property.Write(value); }
        finally { _transactionWriting = false; }
    }

    internal void RollbackTransaction()
    {
        _transactionWriting = true;
        _restoring = true;
        try
        {
            foreach (var original in _original.Values) original.Restore();
            ClearOriginals();
        }
        finally
        {
            _restoring = false;
            _transactionWriting = false;
        }
    }

    internal void EndTransaction() => _transaction = false;

    private void EndUpdate()
    {
        _updates--;
        if (_updates == 0) Commit();
    }

    private void Commit() => CompleteCommit(PlanStandaloneCommit());

    private UiStateChangeSet? PlanStandaloneCommit()
    {
        try { return PlanCommit(); }
        catch
        {
            RollbackTransaction();
            throw;
        }
    }

    private void CompleteCommit(UiStateChangeSet? notification)
    {
        AcceptCommit(notification);
        if (notification is not null) Publish(notification);
    }

    private void ClearOriginals()
    {
        foreach (var original in _original.Values) original.Release();
        _original.Clear();
    }

    internal UiStateChangeSet? PlanCommit()
    {
        if (_original.Count == 0) return null;
        _evaluating = true;
        try
        {
            foreach (var entry in _original)
                entry.Key.PlanChanged = entry.Value.HasChanged;

            foreach (var property in _computed)
            {
                bool evaluate = _original.ContainsKey(property);
                if (!evaluate)
                {
                    foreach (var dependency in property.Dependencies)
                    {
                        if (!dependency.PlanChanged) continue;
                        evaluate = true;
                        break;
                    }
                }
                if (!evaluate) continue;
                property.Recompute(trackChange: true);
                property.PlanChanged = _original.TryGetValue(property, out var original) && original.HasChanged;
            }

            int count = 0;
            ObservableProperty? only = null;
            foreach (var property in _original.Keys)
            {
                if (!property.PlanChanged) continue;
                only = property;
                count++;
            }
            if (count == 0) return null;

            long revision = checked(_snapshot.Revision + 1);
            // Common one-property commit: no temporary hash set, builder or full property scan.
            if (count == 1)
            {
                var delta = _original[only!].Describe();
                var single = new UiStateSnapshot(revision, _snapshot.Values.SetItem(only!.Key, delta.Current));
                return new(single, [delta], isTransaction: _transaction);
            }

            var values = _snapshot.Values.ToBuilder();
            var deltas = new UiPropertyChange[count];
            int index = 0;
            foreach (var property in _properties.Values)
            {
                if (!property.PlanChanged) continue;
                var delta = _original[property].Describe();
                values[property.Key] = delta.Current;
                deltas[index++] = delta;
            }

            var snapshot = new UiStateSnapshot(revision, values.ToImmutable());
            return new(snapshot, deltas, isTransaction: _transaction);
        }
        finally
        {
            foreach (var property in _original.Keys) property.PlanChanged = false;
            _evaluating = false;
        }
    }

    internal void AcceptCommit(UiStateChangeSet? notification)
    {
        if (notification is not null)
        {
            Volatile.Write(ref _snapshot, notification.Snapshot);
            if (PersistentCommitted is { } tracked)
            {
                foreach (var change in notification.Changes)
                {
                    if (change.Key is not { } key || !_persistentKeys.Contains(key)) continue;
                    tracked(notification);
                    break;
                }
            }
        }
        ClearOriginals();
    }

    internal void Publish(UiStateChangeSet notification)
    {
        if (!_publishing && _propertyChanged is null && _subscriptions.Count == 0) return;
        if (_publications.Count == 64)
        {
            _publications.Clear();
            notification = new(notification.Snapshot, [], isInvalidation: true);
        }
        _publications.Enqueue(notification);
        if (_publishing) return;

        List<Exception>? failures = null;
        _publishing = true;
        _publicationDepth++;
        try
        {
            while (_publications.TryDequeue(out var next))
            {
                _subscriptions.RemoveAll(static reference => !reference.TryGetTarget(out _));
                var subscriptions = _subscriptions.ToArray();
                if (_propertyChanged is { } propertyChanged)
                {
                    var handlers = propertyChanged.GetInvocationList();
                    if (next.IsInvalidation) Raise(handlers, InvalidationEvent, ref failures);
                    else foreach (var change in next.Changes) Raise(handlers, _properties[change.Name].ChangeEvent, ref failures);
                }

                foreach (var reference in subscriptions)
                {
                    if (!reference.TryGetTarget(out var subscription)) continue;
                    try { subscription.Deliver(next); }
                    catch (Exception failure) { (failures ??= []).Add(failure); }
                }
            }
        }
        finally { _publicationDepth--; _publishing = false; }

        if (failures is not null) throw new AggregateException(failures).Flatten();
    }

    private void Raise(Delegate[] handlers, PropertyChangedEventArgs args, ref List<Exception>? failures)
    {
        foreach (PropertyChangedEventHandler handler in handlers)
        {
            try { handler(_sender, args); }
            catch (Exception failure) { (failures ??= []).Add(failure); }
        }
    }

    private sealed class Update(ObservableStateCore owner) : IDisposable
    {
        private ObservableStateCore? _owner = owner;

        public void Dispose()
        {
            if (_owner is not { } state) return;
            state.EnsureCanMutate();
            _owner = null;
            state.EndUpdate();
        }
    }
}
