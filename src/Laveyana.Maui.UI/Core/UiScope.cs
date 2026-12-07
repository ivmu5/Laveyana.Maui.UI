using Microsoft.Extensions.DependencyInjection;

namespace Laveyana.Maui.UI.Core;

/// <summary>Owns scoped services, a cancellation signal, and any child scopes.</summary>
/// <remarks>Each node uses a separate DI scope. The tree governs shutdown order.</remarks>
public sealed class UiScope : IAsyncDisposable
{
    private static readonly AsyncLocal<DependencyCallback?> CurrentCallback = new();
    private readonly object _treeGate;
    private readonly UiLifetime _lifetime = new();
    private readonly HashSet<UiScope> _children = new();
    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private UiScope? _parent;
    private IServiceScopeFactory? _factory;
    private AsyncServiceScope? _services;
    private Task? _shutdown;
    private bool _workspaceOwned;

    private UiScope(UiScopeKind kind, IServiceScopeFactory factory, UiScope? parent)
    {
        Kind = kind;
        _treeGate = parent?._treeGate ?? new object();
        _parent = parent;
        _factory = factory;
    }

    /// <summary>Gets the owner category of this scope.</summary>
    public UiScopeKind Kind { get; }

    /// <summary>Gets the token that signals that this scope is closing.</summary>
    public CancellationToken Stopping => _lifetime.Stopping;

    /// <summary>Gets the provider for resolving services in this scope.</summary>
    /// <exception cref="ObjectDisposedException">This scope or one of its owners is closing or closed.</exception>
    public IServiceProvider Services
    {
        get
        {
            AsyncServiceScope services;
            lock (_treeGate)
            {
                EnsureActive();
                services = _services!.Value;
            }
            return services.ServiceProvider;
        }
    }

    internal static UiScope CreateApplication(IServiceScopeFactory factory) =>
        new UiScope(UiScopeKind.Application, factory, null).Initialize(factory);

    internal void ClaimWorkspaceOwnership()
    {
        lock (_treeGate)
        {
            EnsureActive();
            if (_workspaceOwned) throw new InvalidOperationException("The window scope already belongs to a workspace.");
            _workspaceOwned = true;
        }
    }

    /// <summary>Creates a child scope with its own scoped service instances.</summary>
    /// <param name="kind">A session under an application, a window under an application or session, or a page under a window.</param>
    /// <remarks>An overlapping shutdown also closes children whose DI scope is still being created.</remarks>
    /// <exception cref="ArgumentException">The requested kind is invalid under this scope.</exception>
    /// <exception cref="ObjectDisposedException">This scope or one of its owners is closing or closed.</exception>
    public UiScope CreateChild(UiScopeKind kind)
    {
        bool allowed = kind switch
        {
            UiScopeKind.Session => Kind == UiScopeKind.Application,
            UiScopeKind.Window => Kind is UiScopeKind.Application or UiScopeKind.Session,
            UiScopeKind.Page => Kind == UiScopeKind.Window,
            _ => false
        };
        if (!allowed) throw new ArgumentException($"A {kind} scope cannot be created under {Kind}.", nameof(kind));

        UiScope child;
        IServiceScopeFactory factory;
        lock (_treeGate)
        {
            EnsureActive();
            factory = _factory!;
            // Reserve ownership before calling the external DI factory.
            child = new UiScope(kind, factory, this);
            _children.Add(child);
        }
        return child.Initialize(factory);
    }

    private UiScope Initialize(IServiceScopeFactory factory)
    {
        try
        {
            using var callback = new DependencyCallback(this);
            AsyncServiceScope services = factory.CreateAsyncScope();
            lock (_treeGate) _services = services;
        }
        catch
        {
            _initialized.SetResult();
            RequestStop();
            throw;
        }
        _initialized.SetResult();
        return this;
    }

    private void EnsureActive()
    {
        for (UiScope? owner = this; owner is not null; owner = owner._parent)
        {
            ObjectDisposedException.ThrowIf(owner._shutdown is not null, this);
        }
    }

    /// <summary>Starts scope shutdown without joining it. Call from a scope factory or disposal callback.</summary>
    public void RequestStop() => _ = BeginShutdown();

    /// <summary>Signals cancellation and releases child scopes before releasing this scope's DI services.</summary>
    /// <remarks>
    /// All calls observe the same completion. Shutdown attempts cleanup of every child and the owned DI scope even when a step fails.
    /// The scope owner awaits work that uses <see cref="Stopping"/> separately.
    /// </remarks>
    /// <exception cref="AggregateException">One or more shutdown steps failed.</exception>
    /// <exception cref="InvalidOperationException">A DI factory or disposer cannot join its own scope or an owning scope. Use <see cref="RequestStop"/>.</exception>
    public ValueTask DisposeAsync()
    {
        lock (_treeGate)
        {
            for (var callback = CurrentCallback.Value; callback is not null; callback = callback.Previous)
            {
                if (callback.Blocks(this))
                    throw new InvalidOperationException("A scope callback cannot join its own scope or an owner. Use RequestStop.");
            }
        }
        return new(BeginShutdown());
    }

    private Task BeginShutdown()
    {
        TaskCompletionSource completion;
        UiScope[] children;
        lock (_treeGate)
        {
            if (_shutdown is not null) return _shutdown;
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdown = completion.Task;
            children = _children.ToArray();
        }

        _ = CloseAsync(children, completion);
        return completion.Task;
    }

    private async Task CloseAsync(UiScope[] children, TaskCompletionSource completion)
    {
        var pending = new Task[children.Length + 1];
        pending[0] = _lifetime.DisposeAsync().AsTask();
        for (int i = 0; i < children.Length; i++)
        {
            pending[i + 1] = children[i].BeginShutdown();
        }

        Task stopped = Task.WhenAll(pending);
        List<Exception>? failures = null;
        try
        {
            await stopped.ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            failures = stopped.Exception?.InnerExceptions.ToList() ?? [failure];
        }

        try
        {
            await _initialized.Task.ConfigureAwait(false);
            using var callback = new DependencyCallback(this);
            if (_services is { } services) await services.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            (failures ??= []).Add(failure);
        }

        var error = failures is null ? null : new AggregateException(failures).Flatten();
        lock (_treeGate)
        {
            _parent?._children.Remove(this);
            _parent = null;
            _factory = null;
            _services = null;
            if (error is null) completion.SetResult();
            else
            {
                completion.SetException(error);
                _ = completion.Task.Exception;
            }
        }
    }

    private sealed class DependencyCallback : IDisposable
    {
        private UiScope? _scope;
        internal DependencyCallback? Previous { get; }

        internal DependencyCallback(UiScope scope)
        {
            _scope = scope;
            Previous = CurrentCallback.Value;
            CurrentCallback.Value = this;
        }

        // The target's tree gate protects its ownership chain.
        internal bool Blocks(UiScope target)
        {
            var scope = Volatile.Read(ref _scope);
            if (scope?._treeGate != target._treeGate) return false;
            for (; scope is not null; scope = scope._parent)
                if (ReferenceEquals(scope, target)) return true;
            return false;
        }

        public void Dispose()
        {
            Volatile.Write(ref _scope, null);
            CurrentCallback.Value = Previous;
        }
    }
}
