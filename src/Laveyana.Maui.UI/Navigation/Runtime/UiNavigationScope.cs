using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Owns one independent navigation history, presentation, and any nested scopes.</summary>
public sealed class UiNavigationScope : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _commit = new(1, 1);
    private readonly UiLifetime _lifetime = new();
    private readonly HashSet<UiNavigationScope> _children = [];
    private readonly Queue<UiNavigationSnapshot> _notifications = [];
    private readonly UiNavigationOptions _options;
    private readonly NavigationHistory _history;
    private readonly IUiNavigationPresenter _presenter;
    private static readonly AsyncLocal<CallbackFrame?> CurrentCallback = new();
    private Task? _shutdown;
    private UiNavigationService? _service;
    private UiNavigationScope? _parent;
    private UiNavigationSnapshot _snapshot = new(0, [], -1);
    private TaskCompletionSource? _drained;
    private readonly CancellationToken _ownerToken;
    private readonly CancellationTokenRegistration _ownerStopping;
    private int _operations;
    private bool _delivering;
    private bool _closing;

    /// <summary>Creates a navigation scope that owns the supplied presenter.</summary>
    public UiNavigationScope(IUiNavigationPresenter presenter, UiNavigationOptions? options = null)
        : this(presenter, options, default)
    {
    }

    /// <summary>Creates a navigation scope that also closes when its owner signals shutdown.</summary>
    public UiNavigationScope(IUiNavigationPresenter presenter, UiNavigationOptions? options, CancellationToken ownerStopping)
    {
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
        _options = options ?? new();
        if (!Enum.IsDefined(_options.Mode) || !Enum.IsDefined(_options.Reuse) || !Enum.IsDefined(_options.HomePolicy))
            throw new ArgumentException("The navigation scope options contain an invalid value.", nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.HistoryLimit);
        _history = new(_options);
        _ownerToken = ownerStopping;
        _ownerStopping = ownerStopping.Register(static state => ((UiNavigationScope)state!).CloseFromOwner(), this);
    }

    /// <summary>Occurs after a navigation revision commits.</summary>
    public event EventHandler<UiNavigationSnapshot>? Changed;

    /// <summary>Gets a consistent snapshot of the latest committed history.</summary>
    public UiNavigationSnapshot Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>Gets whether Back can dismiss a temporary entry, traverse history, or open Home.</summary>
    public bool CanGoBack
    {
        get
        {
            var snapshot = Snapshot;
            return snapshot.Temporary is not null || snapshot.Position > 0 ||
                (_options.HomePage is { } home && snapshot.Current?.Page.Equals(home) != true);
        }
    }

    /// <summary>Gets whether the current scope can move forward in retained history.</summary>
    public bool CanGoForward
    {
        get
        {
            var snapshot = Snapshot;
            return _options.Mode == UiNavigationMode.History && snapshot.Temporary is null && snapshot.Position + 1 < snapshot.History.Count;
        }
    }

    /// <summary>Gets the most recent observer or preparation cleanup failure.</summary>
    public UiError? LastCallbackError { get; private set; }

    internal bool IsClosing { get { lock (_gate) return _closing; } }

    internal void AttachService(UiNavigationService service)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            if (_service is not null || _operations != 0 || _children.Count != 0 || _delivering)
                throw new InvalidOperationException("Attach a fresh navigation scope before starting operations or creating child scopes.");
            _service = service;
        }
    }

    /// <summary>Creates an independent scope that closes with this one. Managed windows use UiNavigationService.CreateScope.</summary>
    public UiNavigationScope CreateChild(IUiNavigationPresenter presenter, UiNavigationOptions? options = null)
    {
        if (_service is not null) throw new InvalidOperationException("Register child scopes through the window navigation service.");
        return CreateChildCore(presenter, options);
    }

    internal UiNavigationScope CreateChildCore(IUiNavigationPresenter presenter, UiNavigationOptions? options)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            var child = new UiNavigationScope(presenter, options) { _parent = this };
            _children.Add(child);
            return child;
        }
    }

    /// <summary>Opens the configured StartPage when the history is empty.</summary>
    public Task<UiNavigationOutcome> StartAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(UiNavigationAction.Navigate, before => before.Current is null && _options.StartPage is { } start
            ? _history.Navigate(before, start, UiNavigationReuse.AlwaysNew) : null, UiNavigationStatus.Unchanged, cancellationToken, inputAction: UiInputAction.Start);

    /// <summary>Opens an address, applying the specified reuse policy.</summary>
    public Task<UiNavigationOutcome> NavigateAsync(UiPageAddress page, UiNavigationReuse? reuse = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var selected = reuse ?? _options.Reuse;
        if (!Enum.IsDefined(selected)) throw new ArgumentOutOfRangeException(nameof(reuse));
        return ExecuteAsync(UiNavigationAction.Navigate, before => _history.Navigate(before, page, selected), UiNavigationStatus.Unchanged, cancellationToken);
    }

    /// <summary>Replaces the current entry and drops its forward branch.</summary>
    public Task<UiNavigationOutcome> ReplaceAsync(UiPageAddress page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        return ExecuteAsync(UiNavigationAction.Replace, before => _history.Replace(before, page), UiNavigationStatus.Unchanged, cancellationToken);
    }

    /// <summary>Moves back one entry or dismisses the active temporary page.</summary>
    public Task<UiNavigationOutcome> BackAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(UiNavigationAction.Back, _history.Back, UiNavigationStatus.NotHandled, cancellationToken);

    internal Task<UiNavigationOutcome> BackInHistoryAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(UiNavigationAction.Back, _history.BackInHistory, UiNavigationStatus.NotHandled, cancellationToken);

    internal Task<UiNavigationOutcome> DismissTemporaryAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(UiNavigationAction.Back, before => before.Temporary is null ? null : _history.BackInHistory(before),
            UiNavigationStatus.NotHandled, cancellationToken, inputAction: UiInputAction.Cancel);

    private async ValueTask<bool> CheckDepartureAsync(UiNavigationPresentation presentation, CancellationToken token)
    {
        using var guard = _service?.BeginDepartureGuard();
        return await _presenter.CanLeaveAsync(presentation, token).ConfigureAwait(false);
    }

    internal async ValueTask<UiNavigationOutcome> ConfirmDepartureAsync(UiNavigationAction action, CancellationToken cancellationToken)
    {
        if (InCallback) return ReentrantFailure();
        if (!TryBeginOperation(cancellationToken)) return new(UiNavigationStatus.Cancelled, Snapshot);
        var previous = CurrentCallback.Value;
        var frame = new CallbackFrame(this, allowDeferred: false);
        CurrentCallback.Value = frame;
        try
        {
            var before = Snapshot;
            if (before.Current is null) return new(UiNavigationStatus.NotHandled, before);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Stopping);
            ThrowIfStopping(linked.Token, cancellationToken);
            var change = new UiNavigationPresentation(action, before.Current, null);
            bool canLeave = await CheckDepartureAsync(change, linked.Token).ConfigureAwait(false);
            ThrowIfStopping(linked.Token, cancellationToken);
            if (!canLeave) return new(UiNavigationStatus.Rejected, Snapshot);
            return ReferenceEquals(before, Snapshot) ? new(UiNavigationStatus.NotHandled, before)
                : new(UiNavigationStatus.Superseded, Snapshot);
        }
        catch (OperationCanceledException) { return new(UiNavigationStatus.Cancelled, Snapshot); }
        finally
        {
            frame.Close();
            CurrentCallback.Value = previous;
            EndOperation();
        }
    }

    /// <summary>Moves forward in a retained history.</summary>
    public Task<UiNavigationOutcome> ForwardAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(UiNavigationAction.Forward, _history.Forward, UiNavigationStatus.NotHandled, cancellationToken);

    /// <summary>Resets history to the specified address or the configured StartPage.</summary>
    public Task<UiNavigationOutcome> ResetAsync(UiPageAddress? page = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync(UiNavigationAction.Reset, before => _history.Reset(before, page ?? _options.StartPage), UiNavigationStatus.Unchanged, cancellationToken);

    /// <summary>Moves back to the nearest earlier entry with the given address.</summary>
    public Task<UiNavigationOutcome> BackToAsync(UiPageAddress page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        return ExecuteAsync(UiNavigationAction.BackTo, before => _history.BackTo(before, page), UiNavigationStatus.NotHandled, cancellationToken);
    }

    /// <summary>Refreshes the current entry without changing its history identity.</summary>
    public Task<UiNavigationOutcome> RefreshAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(UiNavigationAction.Refresh, before => before.Current is null ? null : NavigationHistory.Refresh(before),
            UiNavigationStatus.NotHandled, cancellationToken);

    /// <summary>Moves to the configured HomePage according to the scope's home policy.</summary>
    public Task<UiNavigationOutcome> HomeAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(UiNavigationAction.Home, _history.Home, UiNavigationStatus.NotHandled, cancellationToken);

    /// <summary>Opens a result session. Awaiting the result holds no navigation gate.</summary>
    public async Task<UiResult<UiPageResult<TResult>>> OpenForResultAsync<TParameters, TResult>(UiPageKey<TParameters> key,
        TParameters parameters, UiNavigationResultMode mode = UiNavigationResultMode.Temporary, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var page = key.At(parameters);
        var session = new UiPageResult<TResult>(this);
        var outcome = await ExecuteAsync(UiNavigationAction.OpenForResult, before => mode == UiNavigationResultMode.Temporary
            ? NavigationHistory.OpenTemporary(before, page, session)
            : _history.Navigate(before, page, UiNavigationReuse.AlwaysNew, session), UiNavigationStatus.NotHandled, cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Status == UiNavigationStatus.Applied) return UiResult<UiPageResult<TResult>>.Success(session);
        if (outcome.Status is UiNavigationStatus.Cancelled or UiNavigationStatus.Rejected or UiNavigationStatus.Superseded)
        {
            session.Cancel();
            return UiResult<UiPageResult<TResult>>.Cancelled();
        }

        var error = outcome.Error ?? new UiError("navigation.result", "The page result session did not open.");
        session.Fail(error);
        return UiResult<UiPageResult<TResult>>.Failure(error);
    }

    /// <summary>Closes admission and requests cancellation without joining shutdown.</summary>
    /// <remarks>Safe from a presenter callback. The external owner must subsequently await DisposeAsync.</remarks>
    public void RequestStop()
    {
        if (_service is { } service && ReferenceEquals(service.Root, this)) service.RequestStop();
        else _ = BeginShutdown();
    }

    /// <summary>Closes the scope and waits for pending operations and presenters.</summary>
    /// <exception cref="InvalidOperationException">Called from an active navigation callback; use RequestStop instead.</exception>
    public ValueTask DisposeAsync()
    {
        VerifyExternalJoin();
        return _service is { } service && ReferenceEquals(service.Root, this)
            ? service.DisposeAsync() : new(BeginShutdown());
    }

    /// <summary>Requests one follow-up navigation after the current successful transition has committed and cleaned up.</summary>
    /// <remarks>Only the current scope's presenter callback may request a follow-up. Returns false outside
    /// that callback, if another follow-up is pending, or during a follow-up. A rejected or superseded
    /// transition drops the request. The original task joins the follow-up, but returns its own outcome.
    /// No follow-up is executed if another transition has already changed the committed snapshot.</remarks>
    public bool TryDeferNavigate(UiPageAddress page, UiNavigationReuse? reuse = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        var selected = reuse ?? _options.Reuse;
        if (!Enum.IsDefined(selected)) throw new ArgumentOutOfRangeException(nameof(reuse));
        return CurrentCallback.Value?.TryDefer(this, page, selected) == true;
    }

    internal static void VerifyExternalJoin()
    {
        if (InCallback || UiNavigationService.InCommand)
            throw new InvalidOperationException("A navigation callback cannot join navigation shutdown. Use RequestStop.");
    }

    internal static bool InCallback => CurrentCallback.Value?.Active == true;

    private UiNavigationOutcome ReentrantFailure() => new(UiNavigationStatus.Failed, Snapshot,
        new UiError("navigation.reentrant", "A navigation callback cannot await another navigation operation. Defer navigation or request it after the transition."));

    private void CloseFromOwner() => RequestStop();

    internal Task<UiNavigationOutcome> CloseResultAsync(IUiPageResult session, Action complete, CancellationToken cancellationToken) =>
        ExecuteAsync(UiNavigationAction.Back, before => ReferenceEquals(before.Current?.Result, session) ? _history.CloseResult(before, session) : null,
            UiNavigationStatus.NotHandled, cancellationToken, complete, inputAction: UiInputAction.CompleteResult);

    private Task<UiNavigationOutcome> ExecuteAsync(UiNavigationAction action, Func<UiNavigationSnapshot, UiNavigationSnapshot?> plan,
        UiNavigationStatus emptyStatus, CancellationToken cancellationToken, Action? completeResult = null,
        UiInputAction? inputAction = null)
    {
        if (InCallback) return Task.FromResult(ReentrantFailure());
        return _service is { } service
            ? service.SubmitScopeAsync(this, inputAction ?? UiNavigationService.ToInput(action),
                token => ExecuteOperationAsync(action, plan, emptyStatus, token, completeResult), cancellationToken)
            : ExecuteOperationAsync(action, plan, emptyStatus, cancellationToken, completeResult);
    }

    // The router and the command coordinator call this trusted entry point only after admission.
    // Standalone routers retain the original independent-scope behavior.
    internal Task<UiNavigationOutcome> ExecuteRoutedAsync(UiInputAction action, CancellationToken token,
        UiPageAddress? page = null, UiNavigationReuse? reuse = null, bool historyOnly = true)
    {
        if (_service is { } service && !service.IsExecuting)
            return Task.FromResult(ReentrantFailure());
        if (action is UiInputAction.Navigate or UiInputAction.Replace or UiInputAction.BackTo)
            ArgumentNullException.ThrowIfNull(page);
        var selected = reuse ?? _options.Reuse;
        if (!Enum.IsDefined(selected)) throw new ArgumentOutOfRangeException(nameof(reuse));
        return action switch
        {
            UiInputAction.Start => ExecuteOperationAsync(UiNavigationAction.Navigate,
                before => before.Current is null && _options.StartPage is { } start
                    ? _history.Navigate(before, start, UiNavigationReuse.AlwaysNew) : null, UiNavigationStatus.Unchanged, token),
            UiInputAction.Navigate => ExecuteOperationAsync(UiNavigationAction.Navigate,
                before => _history.Navigate(before, page!, selected), UiNavigationStatus.Unchanged, token),
            UiInputAction.Replace => ExecuteOperationAsync(UiNavigationAction.Replace,
                before => _history.Replace(before, page!), UiNavigationStatus.Unchanged, token),
            UiInputAction.BackTo => ExecuteOperationAsync(UiNavigationAction.BackTo,
                before => _history.BackTo(before, page!), UiNavigationStatus.NotHandled, token),
            UiInputAction.Reset => ExecuteOperationAsync(UiNavigationAction.Reset,
                before => _history.Reset(before, page ?? _options.StartPage), UiNavigationStatus.Unchanged, token),
            UiInputAction.Back => ExecuteOperationAsync(UiNavigationAction.Back,
                historyOnly ? _history.BackInHistory : _history.Back, UiNavigationStatus.NotHandled, token),
            UiInputAction.Forward => ExecuteOperationAsync(UiNavigationAction.Forward,
                _history.Forward, UiNavigationStatus.NotHandled, token),
            UiInputAction.Home => ExecuteOperationAsync(UiNavigationAction.Home,
                _history.Home, UiNavigationStatus.NotHandled, token),
            UiInputAction.Cancel => ExecuteOperationAsync(UiNavigationAction.Back,
                before => before.Temporary is null ? null : _history.BackInHistory(before), UiNavigationStatus.NotHandled, token),
            UiInputAction.Refresh => ExecuteOperationAsync(UiNavigationAction.Refresh,
                before => before.Current is null ? null : NavigationHistory.Refresh(before), UiNavigationStatus.NotHandled, token),
            _ => Task.FromResult(new UiNavigationOutcome(UiNavigationStatus.NotHandled, Snapshot)),
        };
    }

    private async Task<UiNavigationOutcome> ExecuteOperationAsync(UiNavigationAction action, Func<UiNavigationSnapshot, UiNavigationSnapshot?> plan,
        UiNavigationStatus emptyStatus, CancellationToken cancellationToken, Action? completeResult = null,
        UiNavigationSnapshot? expected = null, bool allowDeferred = true)
    {
        if (InCallback) return ReentrantFailure();
        if (!TryBeginOperation(cancellationToken)) return new(UiNavigationStatus.Cancelled, Snapshot);
        var previous = CurrentCallback.Value;
        var frame = new CallbackFrame(this, allowDeferred);
        CurrentCallback.Value = frame;
        UiNavigationOutcome outcome;
        DeferredNavigation? deferred;
        try
        {
            outcome = await ExecuteCoreAsync(action, plan, emptyStatus, cancellationToken, completeResult, expected)
                .ConfigureAwait(false);
        }
        finally
        {
            deferred = frame.Close();
            CurrentCallback.Value = previous;
            EndOperation();
        }

        if (outcome.Status == UiNavigationStatus.Applied && deferred is { } request)
        {
            try
            {
                Task<UiNavigationOutcome> Follow(CancellationToken token) => ExecuteOperationAsync(UiNavigationAction.Navigate,
                    before => _history.Navigate(before, request.Page, request.Reuse),
                    UiNavigationStatus.Unchanged, token, expected: outcome.Snapshot, allowDeferred: false);
                var followUp = await (_service is { } service
                    ? service.ExecuteDeferredAsync(this, Follow, cancellationToken) : Follow(cancellationToken)).ConfigureAwait(false);
                if (followUp.Error is { } error) LastCallbackError = error;
            }
            catch (OperationCanceledException) { }
            catch (Exception failure) { LastCallbackError = Error("navigation.deferred", failure); }
        }
        return outcome;
    }

    private async Task<UiNavigationOutcome> ExecuteCoreAsync(UiNavigationAction action,
        Func<UiNavigationSnapshot, UiNavigationSnapshot?> plan, UiNavigationStatus emptyStatus,
        CancellationToken cancellationToken, Action? completeResult, UiNavigationSnapshot? expected)
    {
        IUiNavigationActivation? activation = null;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Stopping);
            var token = linked.Token;
            ThrowIfStopping(token, cancellationToken);
            var before = Snapshot;
            if (expected is not null && !ReferenceEquals(expected, before)) return new(UiNavigationStatus.Superseded, before);
            var next = plan(before);
            if (next is null) return new(emptyStatus, before);
            ThrowIfStopping(token, cancellationToken);
            var presentation = new UiNavigationPresentation(action, before.Current, next.Current) { ProposedSnapshot = next };
            if (presentation.Previous is not null)
            {
                bool canLeave = await CheckDepartureAsync(presentation, token).ConfigureAwait(false);
                ThrowIfStopping(token, cancellationToken);
                if (!canLeave) return new(UiNavigationStatus.Rejected, Snapshot);
            }

            ThrowIfStopping(token, cancellationToken);
            if (!ReferenceEquals(before, Snapshot)) return new(UiNavigationStatus.Superseded, Snapshot);
            activation = await _presenter.PrepareAsync(presentation, token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The presenter did not prepare a transition.");
            await _commit.WaitAsync(token).ConfigureAwait(false);
            try
            {
                ThrowIfStopping(token, cancellationToken);
                bool current = ReferenceEquals(before, Snapshot) && (_service is not { } service ||
                    await service.IsPathCurrentAsync(token).ConfigureAwait(false));
                ThrowIfStopping(token, cancellationToken);
                if (!current) return new(UiNavigationStatus.Superseded, Snapshot);

                try
                {
                    await activation.ApplyAsync(token).ConfigureAwait(false);
                    // An apply can suspend or finish before linked cancellation arrives.
                    // Until history is published, restore the previous presentation on cancellation.
                    ThrowIfStopping(token, cancellationToken);
                }
                catch (Exception failure)
                {
                    try { await activation.RollbackAsync().ConfigureAwait(false); }
                    catch (Exception rollback)
                    {
                        return Failure("navigation.rollback", new AggregateException("Applying and restoring the page both failed.", failure, rollback));
                    }
                    throw;
                }

                Volatile.Write(ref _snapshot, next);
                if (before.Current?.Result is { } previous && !ReferenceEquals(previous, next.Current?.Result))
                {
                    if (completeResult is null) previous.Cancel();
                    else completeResult();
                }
                lock (_gate)
                {
                    if (_notifications.Count == 64) _notifications.Clear();
                    _notifications.Enqueue(next);
                }
                return new(UiNavigationStatus.Applied, next);
            }
            finally { _commit.Release(); }
        }
        catch (OperationCanceledException) { return new(UiNavigationStatus.Cancelled, Snapshot); }
        catch (Exception failure) { return Failure("navigation.transition", failure); }
        finally
        {
            if (activation is not null)
            {
                try { await activation.DisposeAsync().ConfigureAwait(false); }
                catch (Exception failure) { LastCallbackError = Error("navigation.cleanup", failure); }
            }
        }
    }

    private void ThrowIfStopping(CancellationToken token, CancellationToken callerToken)
    {
        token.ThrowIfCancellationRequested();
        callerToken.ThrowIfCancellationRequested();
        _ownerToken.ThrowIfCancellationRequested();
        if (IsClosing || _lifetime.Stopping.IsCancellationRequested || _service?.IsCommandStopping == true)
            throw new OperationCanceledException("Navigation is closing.", token);
    }

    private bool TryBeginOperation(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_closing || cancellationToken.IsCancellationRequested) return false;
            _operations++;
            return true;
        }
    }

    private void EndOperation()
    {
        lock (_gate)
        {
            if (--_operations == 0) _drained?.TrySetResult();
        }
        DeliverNotifications();
    }

    private UiNavigationOutcome Failure(string code, Exception error) => new(UiNavigationStatus.Failed, Snapshot, Error(code, error));

    private static UiError Error(string code, Exception error) =>
        new(code, string.IsNullOrWhiteSpace(error.Message) ? "The navigation operation failed." : error.Message);

    private void DeliverNotifications()
    {
        lock (_gate)
        {
            if (_delivering || _closing) return;
            _delivering = true;
        }

        while (true)
        {
            UiNavigationSnapshot? snapshot;
            lock (_gate)
            {
                if (_closing || !_notifications.TryDequeue(out snapshot))
                {
                    _delivering = false;
                    return;
                }
            }

            var handlers = Changed?.GetInvocationList();
            if (handlers is null) continue;
            foreach (EventHandler<UiNavigationSnapshot> handler in handlers)
            {
                try { handler(this, snapshot); }
                catch (Exception failure) { LastCallbackError = Error("navigation.observer", failure); }
            }
        }
    }

    internal Task BeginShutdown()
    {
        UiNavigationScope[] children;
        Task drain;
        TaskCompletionSource completion;
        lock (_gate)
        {
            if (_shutdown is not null) return _shutdown;
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdown = completion.Task;
            _closing = true;
            children = _children.ToArray();
            _children.Clear();
            _notifications.Clear();
            drain = _operations == 0 ? Task.CompletedTask
                : (_drained ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
        _ = CompleteShutdownAsync(children, drain, completion);
        return completion.Task;
    }

    private async Task CompleteShutdownAsync(UiNavigationScope[] children, Task drain, TaskCompletionSource completion)
    {
        var previous = CurrentCallback.Value;
        var frame = new CallbackFrame(this, allowDeferred: false);
        CurrentCallback.Value = frame;
        Exception? error = null;
        try { await StopAsync(children, drain).ConfigureAwait(false); }
        catch (Exception failure) { error = failure; LastCallbackError = Error("navigation.shutdown", failure); }
        finally
        {
            frame.Close();
            CurrentCallback.Value = previous;
            if (error is null) completion.TrySetResult();
            else
            {
                completion.TrySetException(error);
                // RequestStop is non-joining, but external DisposeAsync still observes this fault.
                _ = completion.Task.Exception;
            }
        }
    }

    private async Task StopAsync(UiNavigationScope[] children, Task drain)
    {
        var childrenStopping = children.Select(static child => child.BeginShutdown()).ToArray();
        var cancellation = _lifetime.DisposeAsync().AsTask();
        try { await Task.WhenAll(childrenStopping.Append(cancellation).Append(drain)).ConfigureAwait(false); }
        finally
        {
            var before = Snapshot;
            before.Current?.Result?.Cancel();
            Volatile.Write(ref _snapshot, new UiNavigationSnapshot(before.Revision, [], -1));
            Changed = null;
            if (Interlocked.Exchange(ref _parent, null) is { } parent)
            {
                lock (parent._gate) parent._children.Remove(this);
            }
            _ownerStopping.Unregister();
            try { await _presenter.DisposeAsync().ConfigureAwait(false); }
            finally { _service?.ScopeClosed(this); }
        }
    }
    private sealed record DeferredNavigation(UiPageAddress Page, UiNavigationReuse Reuse);

    // Flow through awaits and library dispatches, not through unrelated UI events.
    // Invalidate the shared frame on exit so a captured ExecutionContext cannot keep the
    // scope or a deferred request alive or prohibit navigation indefinitely.
    private sealed class CallbackFrame(UiNavigationScope scope, bool allowDeferred)
    {
        private readonly object _gate = new();
        private UiNavigationScope? _scope = scope;
        private DeferredNavigation? _deferred;
        internal bool Active => Volatile.Read(ref _scope) is not null;

        internal bool TryDefer(UiNavigationScope owner, UiPageAddress page, UiNavigationReuse reuse)
        {
            lock (_gate)
            {
                if (!allowDeferred || !ReferenceEquals(_scope, owner) || _deferred is not null) return false;
                _deferred = new(page, reuse);
                return true;
            }
        }

        internal DeferredNavigation? Close()
        {
            lock (_gate)
            {
                Volatile.Write(ref _scope, null);
                var result = _deferred;
                _deferred = null;
                return result;
            }
        }
    }
}
