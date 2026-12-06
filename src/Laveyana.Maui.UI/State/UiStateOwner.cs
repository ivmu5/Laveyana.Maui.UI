using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State;

/// <summary>Defines the single, serialized context that may mutate a model or collection.</summary>
/// <remarks>The dispatcher must serialize its callbacks and report access accurately.
/// Without a dispatcher, ownership belongs to the creating managed thread. Snapshot readers
/// do not need access to the owner. Never use a dispatcher which grants access to concurrent callers.</remarks>
public sealed class UiStateOwner : IUiDispatcher
{
    [ThreadStatic] private static UiStateOwner? _threadOwner;
    [ThreadStatic] private static UiStateOwner? _constructionOwner;

    private readonly Thread? _thread;
    private readonly IUiDispatcher? _dispatcher;

    private UiStateOwner() => _thread = Thread.CurrentThread;

    /// <summary>Creates a shared owner backed by a dispatcher supplied by the application.</summary>
    public UiStateOwner(IUiDispatcher dispatcher) =>
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    /// <summary>Captures an explicit dispatcher, the current construction owner, or the current thread.</summary>
    public static UiStateOwner Capture(IUiDispatcher? dispatcher = null) =>
        dispatcher is UiStateOwner owner ? owner :
        dispatcher is not null ? new(dispatcher) :
        _constructionOwner ?? (_threadOwner ??= new());

    /// <inheritdoc />
    public bool IsDispatchRequired =>
        _dispatcher?.IsDispatchRequired ?? !ReferenceEquals(_thread, Thread.CurrentThread);

    /// <summary>Rejects access from outside the owning context.</summary>
    public void VerifyAccess()
    {
        if (IsDispatchRequired)
            throw new InvalidOperationException("State access requires its owning context. Dispatch mutations or read a committed snapshot.");
    }

    /// <inheritdoc />
    public bool TryDispatch(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (!IsDispatchRequired)
        {
            callback();
            return true;
        }

        return _dispatcher?.TryDispatch(callback) ?? false;
    }

    /// <summary>Constructs models, owned collections and transaction contexts under this owner.</summary>
    /// <remarks>The factory must be synchronous. Ownership does not flow into asynchronous continuations
    /// or worker tasks. Existing models are not rebound by this method.</remarks>
    public T Create<T>(Func<T> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        VerifyAccess();
        var previous = _constructionOwner;
        _constructionOwner = this;
        try { return factory(); }
        finally { _constructionOwner = previous; }
    }

    /// <summary>Constructs a model on this owner, dispatching when necessary.</summary>
    /// <remarks>Initialize any snapshot to be read by background work in the factory before returning.</remarks>
    public async ValueTask<T> CreateAsync<T>(Func<T> factory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(factory);
        T result = default!;
        await this.InvokeAsync(() => result = Create(factory), cancellationToken).ConfigureAwait(false);
        return result;
    }
}
