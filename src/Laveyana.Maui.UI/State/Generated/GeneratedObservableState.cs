using System.ComponentModel;
using System.Runtime.ExceptionServices;
using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State.Generated;

/// <summary>Provides the runtime of a source-generated observable model.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IGeneratedObservableModel : IObservableState
{
    /// <summary>Gets the generated state implementation.</summary>
    GeneratedObservableState GeneratedState { get; }
}

/// <summary>Connects compiler-generated model members to the observable runtime.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class GeneratedObservableState : IObservableState
{
    private readonly ObservableStateCore _core;
    private readonly Action<Registration> _register;
    private readonly object _initializationGate = new();
    private ExceptionDispatchInfo? _initializationFailure;
    private int _initializingThread;
    private volatile bool _initialized;

    /// <summary>Creates the state of a generated model and optionally forwards notifications through its existing event.</summary>
    protected GeneratedObservableState(object sender, Action<Registration> register, IObservablePropertyChangedPublisher? publisher, UiStateOwner owner)
    {
        _core = new(sender, owner ?? throw new ArgumentNullException(nameof(owner)));
        _register = register;
        if (publisher is not null)
            _core.PropertyChanged += (_, change) => publisher.PublishObservablePropertyChanged(change);
    }

    /// <summary>Creates a typed key scoped to the declaring model.</summary>
    public static UiKey<T> DefineKey<T>(Type declaringType, string name) =>
        new(name, declaringType ?? throw new ArgumentNullException(nameof(declaringType)));

    /// <summary>Creates metadata for one generated property.</summary>
    public static UiObservablePropertyMetadata Describe<T>(UiKey<T> key, UiObservablePropertyKind kind, params object[] dependencies) =>
        new(key.Name, typeof(T), key, kind, dependencies);

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged
    {
        add => _core.PropertyChanged += value;
        remove => _core.PropertyChanged -= value;
    }

    /// <inheritdoc />
    public long Revision => InitializedCore().Revision;

    /// <inheritdoc />
    public UiStateSnapshot CaptureSnapshot() => InitializedCore().CaptureSnapshot();

    /// <inheritdoc />
    public IDisposable BeginUpdate() => InitializedCore().BeginUpdate();

    /// <inheritdoc />
    public IUiStateSubscription Subscribe(Action<UiStateChangeSet> observer, int pendingCapacity = 32) =>
        InitializedCore().Subscribe(observer, pendingCapacity);

    /// <summary>Applies a generated setter and updates its backing field before publishing changes.</summary>
    protected void Apply<T>(UiKey<T> key, ref T backingField, T value) => InitializedCore().SetGenerated(key, ref backingField, value);

    /// <summary>Gets the cached value for a generated computed getter.</summary>
    protected T ReadComputed<T>(UiKey<T> key) => InitializedCore().ReadComputed(key);

    internal ObservableStateCore TransactionCore => InitializedCore();

    private ObservableStateCore InitializedCore()
    {
        if (_initialized) return _core;
        _core.VerifyAccess();
        int thread = Environment.CurrentManagedThreadId;
        lock (_initializationGate)
        {
            while (_initializingThread != 0 && _initializingThread != thread)
                Monitor.Wait(_initializationGate);
            _initializationFailure?.Throw();
            if (_initialized || _initializingThread == thread) return _core;
            _initializingThread = thread;
        }

        try
        {
            _register(new Registration(_core));
            _core.Seal();
            _initialized = true;
            return _core;
        }
        catch (Exception failure)
        {
            _initializationFailure = ExceptionDispatchInfo.Capture(failure);
            throw;
        }
        finally
        {
            lock (_initializationGate)
            {
                _initializingThread = 0;
                Monitor.PulseAll(_initializationGate);
            }
        }
    }

    /// <summary>Registers generated properties in dependency order during state initialization.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class Registration
    {
        private readonly ObservableStateCore _core;

        internal Registration(ObservableStateCore core) => _core = core;

        /// <summary>Registers a generated source property and its initial value.</summary>
        public void Source<T>(UiKey<T> key, T initialValue) => _core.Register(key, initialValue);

        /// <summary>Registers a writable generated property for typed transaction edits.</summary>
        public void Source<T>(UiKey<T> key, T initialValue, Action<object, T> write) => _core.Register(key, initialValue, write);

        /// <summary>Excludes a registered source property from automatic persistence tracking.</summary>
        public void ExcludeFromPersistence<T>(UiKey<T> key) => _core.ExcludeFromPersistence(key);

        /// <summary>Registers a computed property using previously registered dependencies.</summary>
        public void Computed<T>(UiKey<T> key, Func<T> evaluate, params string[] dependencies) =>
            _core.RegisterComputed(key, evaluate, Array.ConvertAll(dependencies, _core.ResolveProperty));
    }
}
