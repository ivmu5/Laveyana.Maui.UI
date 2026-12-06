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
    private readonly Lazy<Task> _shutdown;
    private UiNavigationScope? _parent;
    private UiNavigationSnapshot _snapshot = new(0, [], -1);
    private TaskCompletionSource? _drained;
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
        _shutdown = new(StopAsync);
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

    /// <summary>Creates an independent scope that closes with this one.</summary>
    public UiNavigationScope CreateChild(IUiNavigationPresenter presenter, UiNavigationOptions? options = null)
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
            ? _history.Navigate(before, start, UiNavigationReuse.AlwaysNew) : null, UiNavigationStatus.Unchanged, cancellationToken);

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
            UiNavigationStatus.NotHandled, cancellationToken);

    internal async ValueTask<UiNavigationOutcome> ConfirmDepartureAsync(UiNavigationAction action, CancellationToken cancellationToken)
    {
        if (!TryBeginOperation(cancellationToken)) return new(UiNavigationStatus.Cancelled, Snapshot);
        try
        {
            var before = Snapshot;
            if (before.Current is null) return new(UiNavigationStatus.NotHandled, before);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Stopping);
            linked.Token.ThrowIfCancellationRequested();
            var change = new UiNavigationPresentation(action, before.Current, null);
            if (!await _presenter.CanLeaveAsync(change, linked.Token).ConfigureAwait(false))
                return new(UiNavigationStatus.Rejected, Snapshot);
            linked.Token.ThrowIfCancellationRequested();
            return ReferenceEquals(before, Snapshot) ? new(UiNavigationStatus.NotHandled, before)
                : new(UiNavigationStatus.Superseded, Snapshot);
        }
        finally { EndOperation(); }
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

    /// <summary>Cancels pending navigation and closes this scope and its nested presenters.</summary>
    public ValueTask DisposeAsync() => new(_shutdown.Value);

    private async void CloseFromOwner()
    {
        try { await DisposeAsync().ConfigureAwait(false); }
        catch (Exception failure) { LastCallbackError = Error("navigation.shutdown", failure); }
    }

    internal Task<UiNavigationOutcome> CloseResultAsync(IUiPageResult session, Action complete, CancellationToken cancellationToken) =>
        ExecuteAsync(UiNavigationAction.Back, before => ReferenceEquals(before.Current?.Result, session) ? _history.CloseResult(before, session) : null,
            UiNavigationStatus.NotHandled, cancellationToken, complete);

    private async Task<UiNavigationOutcome> ExecuteAsync(UiNavigationAction action, Func<UiNavigationSnapshot, UiNavigationSnapshot?> plan,
        UiNavigationStatus emptyStatus, CancellationToken cancellationToken, Action? completeResult = null)
    {
        if (!TryBeginOperation(cancellationToken)) return new(UiNavigationStatus.Cancelled, Snapshot);

        IUiNavigationActivation? activation = null;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Stopping);
            var token = linked.Token;
            var before = Snapshot;
            var next = plan(before);
            if (next is null) return new(emptyStatus, before);
            token.ThrowIfCancellationRequested();
            var presentation = new UiNavigationPresentation(action, before.Current, next.Current) { ProposedSnapshot = next };
            if (presentation.Previous is not null && !await _presenter.CanLeaveAsync(presentation, token).ConfigureAwait(false))
                return new(UiNavigationStatus.Rejected, Snapshot);

            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(before, Snapshot)) return new(UiNavigationStatus.Superseded, Snapshot);
            activation = await _presenter.PrepareAsync(presentation, token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The presenter did not prepare a transition.");
            await _commit.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(before, Snapshot)) return new(UiNavigationStatus.Superseded, Snapshot);

                try { await activation.ApplyAsync(token).ConfigureAwait(false); }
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
            EndOperation();
        }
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

    private async Task StopAsync()
    {
        UiNavigationScope[] children;
        Task drain;
        lock (_gate)
        {
            _closing = true;
            children = _children.ToArray();
            _children.Clear();
            _notifications.Clear();
            drain = _operations == 0 ? Task.CompletedTask
                : (_drained ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }

        var childrenStopping = children.Select(static child => child.DisposeAsync().AsTask()).ToArray();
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
            _ownerStopping.Dispose();
            await _presenter.DisposeAsync().ConfigureAwait(false);
        }
    }
}
