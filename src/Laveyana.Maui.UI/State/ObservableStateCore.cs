using System.Collections.Immutable;
using System.ComponentModel;
using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State;

internal sealed class ObservableStateCore : IObservableState
{
    private readonly object _sender;
    private readonly IUiDispatcher? _owner;
    private readonly Dictionary<string, ObservableProperty> _properties = new(StringComparer.Ordinal);
    private readonly List<ObservableProperty> _computed = new();
    private readonly Dictionary<ObservableProperty, OriginalValue> _original = new();
    private readonly List<WeakReference<ObservableSubscription>> _subscriptions = new();
    private readonly Queue<UiStateChangeSet> _publications = new();
    private UiStateSnapshot _snapshot = new(0, ImmutableDictionary<object, object?>.Empty);
    private int _updates;
    private bool _ready;
    private bool _evaluating;
    private bool _publishing;

    internal ObservableStateCore(object? sender = null, IUiDispatcher? owner = null) =>
        (_sender, _owner) = (sender ?? this, owner);

    public event PropertyChangedEventHandler? PropertyChanged;

    public long Revision => CaptureSnapshot().Revision;

    public UiStateSnapshot CaptureSnapshot() => Volatile.Read(ref _snapshot);

    internal ObservableProperty<T> Register<T>(UiKey<T> key, T initialValue)
    {
        EnsureCanRegister();
        ArgumentNullException.ThrowIfNull(key);
        var property = new ObservableProperty<T>(this, key, initialValue, null, []);
        _properties.Add(key.Name, property);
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
        EnsureCanMutate();
        ArgumentNullException.ThrowIfNull(property);
        if (!ReferenceEquals(property.Owner, this) || property.IsComputed)
            throw new ArgumentException("Only source properties of this state can be assigned.", nameof(property));
        if (!Assign(property, value)) return false;
        if (_updates == 0) Commit();
        return true;
    }

    internal ObservableProperty ResolveProperty(string name) => _properties[name];

    internal T ReadComputed<T>(UiKey<T> key) => ResolveProperty(key).Value;

    internal void SetGenerated<T>(UiKey<T> key, ref T backingField, T value)
    {
        EnsureCanMutate();
        if (!Assign(ResolveProperty(key), value)) return;
        backingField = value;
        if (_updates == 0) Commit();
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
        if (_owner is { IsDispatchRequired: true })
            throw new InvalidOperationException("Observable state mutations and subscriptions must use the owning context.");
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

    private void EndUpdate()
    {
        _updates--;
        if (_updates == 0) Commit();
    }

    private void Commit()
    {
        if (_original.Count == 0) return;
        UiStateChangeSet notification;
        _evaluating = true;
        try
        {
            var changed = new HashSet<ObservableProperty>();
            foreach (var entry in _original)
                if (entry.Value.HasChanged) changed.Add(entry.Key);

            foreach (var property in _computed)
            {
                if (!_original.ContainsKey(property) && !property.Dependencies.Any(changed.Contains)) continue;
                property.Recompute(trackChange: true);
                if (_original.TryGetValue(property, out var original) && original.HasChanged) changed.Add(property);
                else changed.Remove(property);
            }

            if (changed.Count == 0)
            {
                _original.Clear();
                return;
            }

            var values = _snapshot.Values.ToBuilder();
            var deltas = new UiPropertyChange[changed.Count];
            int index = 0;
            foreach (var property in _properties.Values)
            {
                if (!changed.Contains(property)) continue;
                var delta = _original[property].Describe();
                values[property.Key] = delta.Current;
                deltas[index++] = delta;
            }

            var snapshot = new UiStateSnapshot(checked(_snapshot.Revision + 1), values.ToImmutable());
            notification = new(snapshot, deltas);
            Volatile.Write(ref _snapshot, snapshot);
            _original.Clear();
        }
        finally { _evaluating = false; }

        Publish(notification);
    }

    private void Publish(UiStateChangeSet notification)
    {
        if (_publications.Count == 64)
        {
            _publications.Clear();
            notification = new(notification.Snapshot, [], isInvalidation: true);
        }
        _publications.Enqueue(notification);
        if (_publishing) return;

        List<Exception>? failures = null;
        _publishing = true;
        try
        {
            while (_publications.TryDequeue(out var next))
            {
                _subscriptions.RemoveAll(static reference => !reference.TryGetTarget(out _));
                var subscriptions = _subscriptions.ToArray();
                if (PropertyChanged is { } propertyChanged)
                {
                    var handlers = propertyChanged.GetInvocationList();
                    if (next.IsInvalidation) Raise(handlers, new PropertyChangedEventArgs(null), ref failures);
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
        finally { _publishing = false; }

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
