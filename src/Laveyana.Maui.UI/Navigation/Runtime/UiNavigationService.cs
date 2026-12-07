using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Specifies where a window navigation command is offered.</summary>
public enum UiNavigationTargetMode
{
    /// <summary>Uses the deepest active scope and the normal input layer order.</summary>
    Active,
    /// <summary>Addresses the root scope.</summary>
    Root,
    /// <summary>Addresses a named, currently active scope.</summary>
    Explicit,
}

/// <summary>Identifies the command destination without holding a view.</summary>
public readonly record struct UiNavigationTarget(UiNavigationTargetMode Mode, UiKey<UiNavigationScope>? Key = null)
{
    /// <summary>Uses the active navigation path.</summary>
    public static UiNavigationTarget Active => default;
    /// <summary>Uses the root navigation scope.</summary>
    public static UiNavigationTarget Root => new(UiNavigationTargetMode.Root);
    /// <summary>Uses the named active scope.</summary>
    public static UiNavigationTarget Scope(UiKey<UiNavigationScope> key) =>
        new(UiNavigationTargetMode.Explicit, key ?? throw new ArgumentNullException(nameof(key)));
}

/// <summary>A device-independent navigation command. The source and gesture are diagnostic/binding information.</summary>
public sealed record UiNavigationCommand(UiInputAction Action, UiNavigationTarget Target = default,
    UiPageAddress? Page = null, UiNavigationReuse? Reuse = null, UiInputSource Source = UiInputSource.Programmatic,
    UiInputGesture? Gesture = null);

/// <summary>Configures bounded command admission for a window.</summary>
public sealed class UiNavigationServiceOptions
{
    /// <summary>Maximum outstanding commands, including the executing command.</summary>
    public int Capacity { get; init; } = 64;
    /// <summary>Replace adjacent pending Navigate requests for the same destination scope, never Back or result sessions.</summary>
    public bool SupersedePendingNavigations { get; init; } = true;
}

/// <summary>Owns one window's command coordinator, active scope tree, and input route.</summary>
/// <remarks>Construct on the owner before using the root. Scope methods remain compatible, but managed
/// scopes submit through this coordinator. Use the service's Back/Forward/Home for automatic routing.</remarks>
public sealed class UiNavigationService : IAsyncDisposable
{
    private static readonly AsyncLocal<CommandFrame?> Current = new();
    private readonly object _gate = new();
    private readonly List<Pending> _queue = [];
    private readonly Dictionary<UiKey<UiNavigationScope>, Node> _nodes = [];
    private readonly UiNavigationServiceOptions _options;
    private readonly UiNavigationConfiguration? _configuration;
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _stopping;
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IDisposable _rootRoute, _homeRoute;
    private readonly CancellationToken _ownerToken;
    private readonly CancellationTokenRegistration _ownerStopping;
    private bool _pumping, _executing, _closing, _ready;
    private Task? _shutdown;
    private long _order;
    // A reservation belongs to the executing command, not to the current
    // visual tree. Keep its tombstone until that command actually finishes.
    private GuardDismissal? _guardDismissal;

    /// <summary>Attaches the window's existing input adapter and takes ownership of a fresh root scope.</summary>
    public UiNavigationService(UiInputRouter input, UiNavigationScope root, UiNavigationServiceOptions? options = null,
        CancellationToken ownerStopping = default)
        : this(input, root, options, ownerStopping, null)
    {
    }

    internal UiNavigationService(UiInputRouter input, UiNavigationScope root, UiNavigationServiceOptions? options,
        CancellationToken ownerStopping, UiNavigationConfiguration? configuration)
    {
        Input = input ?? throw new ArgumentNullException(nameof(input));
        Root = root ?? throw new ArgumentNullException(nameof(root));
        _options = options ?? new();
        _configuration = configuration;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.Capacity);
        VerifyOwner();
        _stopping = _stop.Token;
        _ownerToken = ownerStopping;
        Input.AttachService(this);
        IDisposable? rootRoute = null, homeRoute = null;
        try
        {
            _rootRoute = rootRoute = Input.RegisterNavigationCore(UiInputLayer.PageScope, Root, null, 0);
            _homeRoute = homeRoute = Input.RegisterHomeCore(Root);
            Root.AttachService(this);
        }
        catch
        {
            homeRoute?.Dispose();
            rootRoute?.Dispose();
            Input.DetachService(this);
            _stop.Dispose();
            throw;
        }
        _ownerStopping = ownerStopping.Register(static state => ((UiNavigationService)state!).RequestStop(), this);
        lock (_gate)
        {
            _ready = true;
            if (_closing) _ownerStopping.Unregister();
        }
    }

    /// <summary>Gets the same input router used by native adapters, controls and overlay targets.</summary>
    public UiInputRouter Input { get; }
    /// <summary>Gets the explicitly addressed root scope.</summary>
    public UiNavigationScope Root { get; }
    /// <summary>Gets the most recent shutdown failure, if any.</summary>
    public UiError? LastError { get; private set; }
    /// <summary>Gets the number of admitted commands waiting or executing.</summary>
    public int OutstandingCount { get { lock (_gate) return _queue.Count + (_executing ? 1 : 0); } }

    internal static bool InCommand => Current.Value?.Active == true;
    internal bool IsExecuting => ReferenceEquals(Current.Value?.Service, this);
    internal bool IsClosing { get { lock (_gate) return _closing; } }
    internal bool IsCommandStopping => _ownerToken.IsCancellationRequested ||
        (Current.Value is { } frame && ReferenceEquals(frame.Service, this) && frame.CallerToken.IsCancellationRequested) || IsClosing;

    /// <summary>Registers a named child under the root or another named scope.</summary>
    /// <remarks>The selection predicate runs on the window owner, must be pure, and includes the parent's active state.
    /// Create and dispose scopes on the owner. More recently registered siblings take precedence at equal depth.</remarks>
    public UiNavigationScope CreateScope(UiKey<UiNavigationScope> key, IUiNavigationPresenter presenter,
        Func<bool> isSelected, UiNavigationOptions? options = null, UiKey<UiNavigationScope>? parent = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(presenter);
        ArgumentNullException.ThrowIfNull(isSelected);
        VerifyOwner();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            if (_nodes.ContainsKey(key)) throw new ArgumentException("The scope key is already registered.", nameof(key));
            var owner = parent is null ? null : _nodes.GetValueOrDefault(parent)
                ?? throw new ArgumentException("Unknown parent scope.", nameof(parent));
            var scope = (owner?.Scope ?? Root).CreateChildCore(presenter, options ?? _configuration?.OptionsFor(key));
            scope.AttachService(this);
            var node = new Node(key, scope, owner, isSelected, ++_order);
            node.Route = Input.RegisterNavigationCore(UiInputLayer.NestedScope, scope, () => ActivePath.Contains(node), node.Depth);
            _nodes.Add(key, node);
            return scope;
        }
    }

    /// <summary>Gets a registered scope. Its operations are explicitly addressed and coordinated.</summary>
    public UiNavigationScope Scope(UiKey<UiNavigationScope> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate) return _nodes.TryGetValue(key, out var node) ? node.Scope
            : throw new KeyNotFoundException($"Unknown navigation scope '{key.Name}'.");
    }

    /// <summary>Routes Back through the active surfaces and navigation path.</summary>
    public Task<UiNavigationOutcome> BackAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(new(UiInputAction.Back), cancellationToken);
    /// <summary>Routes Forward through the active navigation path.</summary>
    public Task<UiNavigationOutcome> ForwardAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(new(UiInputAction.Forward), cancellationToken);
    /// <summary>Routes Home through active guards and the configured root Home.</summary>
    public Task<UiNavigationOutcome> HomeAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(new(UiInputAction.Home), cancellationToken);
    /// <summary>Cancels a transient interaction through the active surfaces.</summary>
    public Task<UiNavigationOutcome> CancelAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(new(UiInputAction.Cancel), cancellationToken);
    /// <summary>Refreshes the active presentation.</summary>
    public Task<UiNavigationOutcome> RefreshAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(new(UiInputAction.Refresh), cancellationToken);
    /// <summary>Opens an address in the selected or explicitly named scope.</summary>
    public Task<UiNavigationOutcome> NavigateAsync(UiPageAddress page, UiNavigationTarget target = default,
        UiNavigationReuse? reuse = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync(new(UiInputAction.Navigate, target, page, reuse), cancellationToken);

    /// <summary>Submits a command to the bounded window coordinator.</summary>
    public Task<UiNavigationOutcome> ExecuteAsync(UiNavigationCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        Validate(command);
        if (!InCommand && !UiNavigationScope.InCallback &&
            command.Target.Mode == UiNavigationTargetMode.Active &&
            command.Source != UiInputSource.Programmatic &&
            command.Action is (UiInputAction.Back or UiInputAction.Cancel))
        {
            GuardDismissal? dismissal;
            lock (_gate) dismissal = _guardDismissal;
            if (dismissal is not null)
                return DismissGuardAsync(dismissal, cancellationToken);
        }
        return Submit(token => ExecuteCommandCoreAsync(command, token), cancellationToken,
            command.Action == UiInputAction.Navigate ? command.Target : null);
    }

    // Only the actual CanLeave callback may opt in. Never grant a general
    // reentrant navigation permit to a presenter, scope or input target.
    internal IDisposable? BeginDepartureGuard()
    {
        if (Current.Value is not { } frame || !ReferenceEquals(frame.Service, this)) return null;
        lock (_gate)
        {
            if (_closing || frame.Guard is not null) return null;
            return frame.Guard = new DepartureGuard(this, frame);
        }
    }

    internal void RegisterGuardDismissal(Func<UiInputOutcome> dismiss)
    {
        VerifyOwner();
        if (Current.Value is not { } frame || !ReferenceEquals(frame.Service, this)) return;
        lock (_gate)
        {
            if (_closing || frame.Guard is not { } guard) return;
            if (_guardDismissal is { } previous) previous.Dismiss = null;
            _guardDismissal = new(frame, guard, dismiss);
        }
    }

    private async Task<UiNavigationOutcome> DismissGuardAsync(GuardDismissal reservation, CancellationToken token)
    {
        var result = new UiInputOutcome(UiInputStatus.Cancelled);
        try
        {
            await Input.Owner.InvokeAsync(() =>
            {
                Func<UiInputOutcome>? dismiss;
                lock (_gate)
                {
                    if (_closing || _ownerToken.IsCancellationRequested || token.IsCancellationRequested ||
                        !ReferenceEquals(_guardDismissal, reservation) || !reservation.Frame.Active ||
                        reservation.Frame.CallerToken.IsCancellationRequested ||
                        !ReferenceEquals(reservation.Frame.Guard, reservation.Guard)) return;
                    dismiss = reservation.Dismiss;
                    // Reserve the exact callback during the owner-thread
                    // attempt; never route another target or queue a Back.
                    reservation.Dismiss = null;
                }
                if (dismiss is null) return;
                result = dismiss();
                // A temporarily covered confirmation may become top again.
                // Retry only the same still-active registration after refusal.
                if (result.Status == UiInputStatus.Cancelled)
                    lock (_gate)
                        if (ReferenceEquals(_guardDismissal, reservation) &&
                            ReferenceEquals(reservation.Frame.Guard, reservation.Guard))
                            reservation.Dismiss = dismiss;
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception failure)
        {
            result = new(UiInputStatus.Failed, new("navigation.guard.dismiss",
                string.IsNullOrWhiteSpace(failure.Message) ? "Confirmation dismissal failed." : failure.Message));
        }
        return FromInput(result, Root, relative: true);
    }

    private sealed class DepartureGuard(UiNavigationService service, CommandFrame frame) : IDisposable
    {
        public void Dispose()
        {
            lock (service._gate)
            {
                if (!ReferenceEquals(frame.Guard, this)) return;
                frame.Guard = null;
                if (service._guardDismissal is { } reservation && ReferenceEquals(reservation.Guard, this))
                    reservation.Dismiss = null;
            }
        }
    }

    private sealed class GuardDismissal(CommandFrame frame, DepartureGuard guard, Func<UiInputOutcome> dismiss)
    {
        internal CommandFrame Frame { get; } = frame;
        internal DepartureGuard Guard { get; } = guard;
        internal Func<UiInputOutcome>? Dismiss = dismiss;
    }

    internal async ValueTask<UiInputOutcome> RouteInputAsync(UiInputRequest input, CancellationToken cancellationToken)
    {
        var result = await ExecuteAsync(new(input.Action, Source: input.Source, Gesture: input.Gesture), cancellationToken)
            .ConfigureAwait(false);
        return UiInputRouter.FromNavigation(result);
    }

    internal Task<UiNavigationOutcome> SubmitScopeAsync(UiNavigationScope scope, UiInputAction action,
        Func<CancellationToken, Task<UiNavigationOutcome>> execute, CancellationToken cancellationToken)
    {
        // Direct scope methods share admission and guards, including typed result-session operations.
        return Submit(token => ExecuteScopeCoreAsync(scope, new(action), execute, token), cancellationToken,
            action == UiInputAction.Navigate ? TargetOf(scope) : null, scope);
    }

    private UiNavigationTarget TargetOf(UiNavigationScope scope)
    {
        if (ReferenceEquals(scope, Root)) return UiNavigationTarget.Root;
        lock (_gate)
        {
            var node = _nodes.Values.FirstOrDefault(node => ReferenceEquals(node.Scope, scope));
            return node is null ? new(UiNavigationTargetMode.Explicit) : UiNavigationTarget.Scope(node.Key);
        }
    }

    private async Task<UiNavigationOutcome> ExecuteCommandCoreAsync(UiNavigationCommand command, CancellationToken token)
    {
        var input = new UiInputRequest(command.Action, command.Source) { Gesture = command.Gesture };
        bool relative = IsRelative(command.Action);
        if (relative && command.Target.Mode == UiNavigationTargetMode.Active)
        {
            var through = command.Source is UiInputSource.SystemBack or UiInputSource.PredictiveBack
                ? UiInputLayer.Platform : UiInputLayer.Home;
            var routed = await Input.RouteCoreAsync(input, token, through, ValidatePath).ConfigureAwait(false);
            return FromInput(routed, Root, relative);
        }

        UiNavigationScope? target = null;
        // The command captured one active path when it began executing.
        target = Resolve(command.Target);
        if (target is null) return new(UiNavigationStatus.NotHandled, Root.Snapshot);
        var scope = target;
        return await ExecuteScopeCoreAsync(scope, input,
            t => scope.ExecuteRoutedAsync(command.Action, t, command.Page, command.Reuse, historyOnly: false), token)
            .ConfigureAwait(false);
    }

    // A modal presenter can own a scope transition, but must never re-submit
    // a command from inside router preflight or let an exhausted scope fall through.
    internal bool OwnsScope(UiNavigationScope scope)
    {
        lock (_gate)
            return !_closing && (ReferenceEquals(scope, Root) ||
                _nodes.Values.Any(node => ReferenceEquals(node.Scope, scope)));
    }

    internal async ValueTask<UiInputOutcome> RouteOverlayBackAsync(UiNavigationScope scope, CancellationToken token)
    {
        if (!IsExecuting || IsCommandStopping || !OwnsScope(scope) || scope.IsClosing ||
            !ReferenceEquals(ActivePath.FirstOrDefault()?.Scope ?? Root, scope))
            return new(UiInputStatus.Cancelled);
        if (!await IsPathCurrentAsync(token).ConfigureAwait(false))
            return new(UiInputStatus.Cancelled);
        var outcome = await scope.ExecuteRoutedAsync(UiInputAction.Back, token).ConfigureAwait(false);
        var result = UiInputRouter.FromNavigation(outcome);
        return result.Status == UiInputStatus.NotHandled
            ? new(UiInputStatus.Cancelled) { Navigation = new UiNavigationOutcome(UiNavigationStatus.Rejected, scope.Snapshot) }
            : result;
    }

    private async Task<UiNavigationOutcome> ExecuteScopeCoreAsync(UiNavigationScope scope, UiInputRequest input,
        Func<CancellationToken, Task<UiNavigationOutcome>> execute, CancellationToken token)
    {
        if (IsCommandStopping || scope.IsClosing) return new(UiNavigationStatus.Cancelled, scope.Snapshot);
        var path = ActivePath;
        if (!IsOnPath(scope, path)) return new(UiNavigationStatus.Rejected, scope.Snapshot);
        var preflight = await Input.RouteCoreAsync(input, token, UiInputLayer.Focus, ValidatePath).ConfigureAwait(false);
        if (preflight.Status != UiInputStatus.NotHandled)
        {
            if (!IsRelative(input.Action) && preflight.Status == UiInputStatus.Handled)
                return new(UiNavigationStatus.Rejected, scope.Snapshot, preflight.Error);
            return FromInput(preflight, scope, IsRelative(input.Action));
        }
        if (input.Action is not (UiInputAction.Refresh or UiInputAction.Cancel or UiInputAction.Start))
        {
            foreach (var node in path)
            {
                if (!node.IsDescendantOf(scope, Root)) continue;
                if (!await IsPathCurrentAsync(token).ConfigureAwait(false))
                    return new(UiNavigationStatus.Superseded, scope.Snapshot);
                var departure = await node.Scope.ConfirmDepartureAsync(ToNavigation(input.Action), token).ConfigureAwait(false);
                if (departure.Status != UiNavigationStatus.NotHandled) return departure;
            }
        }
        if (!await IsPathCurrentAsync(token).ConfigureAwait(false))
            return new(UiNavigationStatus.Superseded, scope.Snapshot);
        return await execute(token).ConfigureAwait(false);
    }

    private Node[] ActivePath => Current.Value?.Path ?? [];

    private bool IsOnPath(UiNavigationScope scope, Node[] path) =>
        ReferenceEquals(scope, Root) || path.Any(node => ReferenceEquals(node.Scope, scope));

    // Evaluated only on the owning dispatcher. Select one branch; never fall through into an unrelated sibling.
    private Node[] CapturePath()
    {
        Node[] nodes;
        lock (_gate) nodes = _nodes.Values.ToArray();
        var selected = nodes.Where(node => node.IsSelected()).OrderByDescending(node => node.Depth)
            .ThenByDescending(node => node.Order).FirstOrDefault();
        if (selected is null) return [];
        var path = new Node[selected.Depth];
        for (int i = 0; i < path.Length; i++, selected = selected!.Parent) path[i] = selected!;
        return path;
    }

    private UiInputOutcome? ValidatePath() => IsCommandStopping
        ? UiInputRouter.FromNavigation(new(UiNavigationStatus.Cancelled, Root.Snapshot))
        : CapturePath().SequenceEqual(ActivePath) ? null
        : UiInputRouter.FromNavigation(new(UiNavigationStatus.Superseded, Root.Snapshot));

    internal async ValueTask<bool> IsPathCurrentAsync(CancellationToken token)
    {
        UiInputOutcome? invalidation = null;
        await Input.Owner.InvokeAsync(() => invalidation = ValidatePath(), token).ConfigureAwait(false);
        if (invalidation?.Navigation?.Status == UiNavigationStatus.Cancelled)
            throw new OperationCanceledException("Navigation is closing.", token);
        return invalidation is null;
    }

    internal async Task<UiNavigationOutcome> ExecuteDeferredAsync(UiNavigationScope scope,
        Func<CancellationToken, Task<UiNavigationOutcome>> execute, CancellationToken token)
    {
        // The original commit can legitimately change the selected branch. A deferred command is a
        // new route inside the current admission; capture its new path and re-run transient guards.
        var frame = Current.Value!;
        await Input.Owner.InvokeAsync(() => frame.Path = CapturePath(), token).ConfigureAwait(false);
        return await ExecuteScopeCoreAsync(scope, new(UiInputAction.Navigate), execute, token).ConfigureAwait(false);
    }

    private UiNavigationScope? Resolve(UiNavigationTarget target) => target.Mode switch
    {
        UiNavigationTargetMode.Root => Root,
        UiNavigationTargetMode.Explicit => ActivePath.FirstOrDefault(node => node.Key == target.Key)?.Scope,
        _ => ActivePath.FirstOrDefault()?.Scope ?? Root,
    };

    private static bool IsRelative(UiInputAction action) =>
        action is UiInputAction.Back or UiInputAction.Forward or UiInputAction.Home or UiInputAction.Cancel or UiInputAction.Refresh;

    private static UiNavigationOutcome FromInput(UiInputOutcome outcome, UiNavigationScope scope, bool relative) =>
        outcome.Navigation ?? new(outcome.Status switch
        {
            UiInputStatus.Handled => relative ? UiNavigationStatus.Applied : UiNavigationStatus.Rejected,
            UiInputStatus.Cancelled => UiNavigationStatus.Cancelled,
            UiInputStatus.Failed => UiNavigationStatus.Failed,
            _ => UiNavigationStatus.NotHandled,
        }, scope.Snapshot, outcome.Error);

    internal static UiInputAction ToInput(UiNavigationAction action) => action switch
    {
        UiNavigationAction.Navigate => UiInputAction.Navigate,
        UiNavigationAction.Replace => UiInputAction.Replace,
        UiNavigationAction.Back => UiInputAction.Back,
        UiNavigationAction.Forward => UiInputAction.Forward,
        UiNavigationAction.Reset => UiInputAction.Reset,
        UiNavigationAction.BackTo => UiInputAction.BackTo,
        UiNavigationAction.Refresh => UiInputAction.Refresh,
        UiNavigationAction.Home => UiInputAction.Home,
        UiNavigationAction.OpenForResult => UiInputAction.OpenForResult,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private static UiNavigationAction ToNavigation(UiInputAction action) => action switch
    {
        UiInputAction.Navigate or UiInputAction.Start => UiNavigationAction.Navigate,
        UiInputAction.Replace => UiNavigationAction.Replace,
        UiInputAction.Back or UiInputAction.Cancel or UiInputAction.CompleteResult => UiNavigationAction.Back,
        UiInputAction.Forward => UiNavigationAction.Forward,
        UiInputAction.Reset => UiNavigationAction.Reset,
        UiInputAction.BackTo => UiNavigationAction.BackTo,
        UiInputAction.Refresh => UiNavigationAction.Refresh,
        UiInputAction.Home => UiNavigationAction.Home,
        UiInputAction.OpenForResult => UiNavigationAction.OpenForResult,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private static void Validate(UiNavigationCommand command)
    {
        if (!Enum.IsDefined(command.Action) || !Enum.IsDefined(command.Target.Mode) || !Enum.IsDefined(command.Source) ||
            command.Gesture is { } gesture && !Enum.IsDefined(gesture) ||
            command.Reuse is { } reuse && !Enum.IsDefined(reuse))
            throw new ArgumentOutOfRangeException(nameof(command));
        if ((command.Target.Mode == UiNavigationTargetMode.Explicit) != (command.Target.Key is not null))
            throw new ArgumentException("An explicit target requires exactly one scope key.", nameof(command));
        if (command.Action is UiInputAction.OpenForResult or UiInputAction.CompleteResult)
            throw new ArgumentException("Use the typed scope or result-session API.", nameof(command));
        if (command.Action is UiInputAction.Navigate or UiInputAction.Replace or UiInputAction.BackTo)
            ArgumentNullException.ThrowIfNull(command.Page);
        else if (command.Page is not null && command.Action != UiInputAction.Reset)
            throw new ArgumentException("This command does not accept a page.", nameof(command));
        if (command.Reuse is not null && command.Action != UiInputAction.Navigate)
            throw new ArgumentException("Reuse applies only to Navigate.", nameof(command));
    }

    private async Task<UiNavigationOutcome> Submit(Func<CancellationToken, Task<UiNavigationOutcome>> execute,
        CancellationToken token, UiNavigationTarget? supersede, UiNavigationScope? target = null)
    {
        var snapshotOwner = target ?? Root;
        if (InCommand || UiNavigationScope.InCallback)
            return new(UiNavigationStatus.Failed, snapshotOwner.Snapshot,
                new("navigation.reentrant", "Request a deferred transition from the presenter instead of awaiting another command."));
        if (token.IsCancellationRequested) return new(UiNavigationStatus.Cancelled, snapshotOwner.Snapshot);
        var pending = new Pending(execute, token, supersede, snapshotOwner);
        using var registration = token.UnsafeRegister(_ => CancelPending(pending), null);
        Pending? displaced = null;
        bool start = false;
        lock (_gate)
        {
            if (_closing || _ownerToken.IsCancellationRequested || token.IsCancellationRequested)
                return new(UiNavigationStatus.Cancelled, snapshotOwner.Snapshot);
            if (!_ready) return new(UiNavigationStatus.Failed, snapshotOwner.Snapshot, new("navigation.initializing", "Configure the service before submitting commands."));
            if (_options.SupersedePendingNavigations && supersede is not null && _queue.Count > 0 &&
                _queue[^1].Supersede == supersede)
            {
                displaced = _queue[^1];
                _queue[^1] = pending;
            }
            else
            {
                if (_queue.Count + (_executing ? 1 : 0) >= _options.Capacity)
                    return new(UiNavigationStatus.Failed, snapshotOwner.Snapshot,
                        new("navigation.capacity", "The window navigation queue is full."));
                _queue.Add(pending);
            }
            if (!_pumping) { _pumping = true; start = true; }
        }
        if (displaced is not null) displaced.Completion.TrySetResult(new(UiNavigationStatus.Superseded, displaced.Owner.Snapshot));
        if (start) _ = PumpAsync();
        return await pending.Completion.Task.ConfigureAwait(false);
    }

    private void CancelPending(Pending pending)
    {
        bool removed;
        lock (_gate) removed = _queue.Remove(pending);
        if (removed) pending.Completion.TrySetResult(new(UiNavigationStatus.Cancelled, pending.Owner.Snapshot));
    }

    private async Task PumpAsync()
    {
        while (true)
        {
            Pending pending;
            lock (_gate)
            {
                if (_queue.Count == 0)
                {
                    _pumping = false;
                    if (_closing) _drained.TrySetResult();
                    return;
                }
                pending = _queue[0];
                _queue.RemoveAt(0);
                _executing = true;
            }

            Task<UiNavigationOutcome> work = null!;
            if (pending.Context is { } context)
                ExecutionContext.Run(context, _ => work = ExecutePendingAsync(pending), null);
            else work = ExecutePendingAsync(pending);
            var outcome = await work.ConfigureAwait(false);
            lock (_gate) _executing = false;
            pending.Completion.TrySetResult(outcome);
        }
    }

    private async Task<UiNavigationOutcome> ExecutePendingAsync(Pending pending)
    {
        var previous = Current.Value;
        var frame = new CommandFrame(this, pending.Token);
        Current.Value = frame;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stopping, pending.Token);
            if (IsCommandStopping) return new(UiNavigationStatus.Cancelled, pending.Owner.Snapshot);
            linked.Token.ThrowIfCancellationRequested();
            await Input.Owner.InvokeAsync(() => frame.Path = CapturePath(), linked.Token).ConfigureAwait(false);
            return await pending.Execute(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return new(UiNavigationStatus.Cancelled, pending.Owner.Snapshot); }
        catch (Exception failure)
        {
            return new(UiNavigationStatus.Failed, pending.Owner.Snapshot,
                new("navigation.command", string.IsNullOrWhiteSpace(failure.Message) ? "Navigation failed." : failure.Message));
        }
        finally
        {
            lock (_gate)
            {
                if (_guardDismissal is { } reservation && ReferenceEquals(reservation.Frame, frame))
                {
                    reservation.Dismiss = null;
                    _guardDismissal = null;
                }
                frame.Close();
            }
            Current.Value = previous;
        }
    }

    /// <summary>Closes admission, cancels queued/active commands and requests root shutdown without joining.</summary>
    public void RequestStop() => _ = BeginShutdown();

    /// <summary>Joins the coordinator and all owned navigation scopes. Call from the external window owner.</summary>
    public ValueTask DisposeAsync()
    {
        UiNavigationScope.VerifyExternalJoin();
        return new(BeginShutdown());
    }

    internal Task BeginShutdown()
    {
        Pending[] waiting;
        TaskCompletionSource completion;
        lock (_gate)
        {
            if (_shutdown is not null) return _shutdown;
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdown = completion.Task;
            _closing = true;
            waiting = _queue.ToArray();
            _queue.Clear();
            if (!_pumping) _drained.TrySetResult();
        }
        foreach (var item in waiting) item.Completion.TrySetResult(new(UiNavigationStatus.Cancelled, item.Owner.Snapshot));
        _ = CloseAsync(completion);
        return completion.Task;
    }

    private async Task CloseAsync(TaskCompletionSource completion)
    {
        List<Exception> failures = [];
        var previous = Current.Value;
        var frame = new CommandFrame(this);
        Current.Value = frame;
        try
        {
            try { await _stop.CancelAsync().ConfigureAwait(false); }
            catch (Exception failure) { failures.Add(failure); }
            await _drained.Task.ConfigureAwait(false);
            try { await Root.BeginShutdown().ConfigureAwait(false); }
            catch (Exception failure) { failures.Add(failure); }
            _rootRoute.Dispose();
            _homeRoute.Dispose();
            Node[] nodes;
            lock (_gate) { nodes = _nodes.Values.ToArray(); _nodes.Clear(); }
            foreach (var node in nodes) node.Route?.Dispose();
            _ownerStopping.Unregister();
            _stop.Dispose();
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            frame.Close();
            Current.Value = previous;
            if (failures.Count == 0) completion.TrySetResult();
            else
            {
                var failure = new AggregateException(failures);
                LastError = new("navigation.shutdown", failure.Message);
                completion.TrySetException(failure);
                _ = completion.Task.Exception;
            }
        }
    }

    internal void ScopeClosed(UiNavigationScope scope)
    {
        Node? removed;
        lock (_gate)
        {
            removed = _nodes.Values.FirstOrDefault(node => ReferenceEquals(node.Scope, scope));
            if (removed is not null) _nodes.Remove(removed.Key);
        }
        removed?.Route?.Dispose();
    }

    private void VerifyOwner()
    {
        if (Input.Owner.IsDispatchRequired) throw new InvalidOperationException("Configure navigation on the window dispatcher.");
    }

    private sealed class CommandFrame(UiNavigationService owner, CancellationToken callerToken = default)
    {
        private UiNavigationService? _owner = owner;
        internal UiNavigationService? Service => Volatile.Read(ref _owner);
        internal bool Active => Service is not null;
        internal CancellationToken CallerToken = callerToken;
        internal Node[] Path = [];
        internal DepartureGuard? Guard;
        internal void Close() { Volatile.Write(ref _owner, null); CallerToken = default; Path = []; Guard = null; }
    }

    private sealed class Pending(Func<CancellationToken, Task<UiNavigationOutcome>> execute, CancellationToken token,
        UiNavigationTarget? supersede, UiNavigationScope owner)
    {
        internal UiNavigationScope Owner { get; } = owner;
        internal Func<CancellationToken, Task<UiNavigationOutcome>> Execute { get; } = execute;
        internal CancellationToken Token { get; } = token;
        internal ExecutionContext? Context { get; } = ExecutionContext.Capture();
        internal UiNavigationTarget? Supersede { get; } = supersede;
        internal TaskCompletionSource<UiNavigationOutcome> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Node(UiKey<UiNavigationScope> key, UiNavigationScope scope, Node? parent,
        Func<bool> selected, long order)
    {
        internal UiKey<UiNavigationScope> Key { get; } = key;
        internal UiNavigationScope Scope { get; } = scope;
        internal Node? Parent { get; } = parent;
        internal int Depth { get; } = (parent?.Depth ?? 0) + 1;
        internal long Order { get; } = order;
        internal IDisposable? Route;
        internal bool IsSelected() => !Scope.IsClosing && (Parent?.IsSelected() ?? true) && selected();
        internal bool IsDescendantOf(UiNavigationScope ancestor, UiNavigationScope root)
        {
            if (ReferenceEquals(Scope, ancestor)) return false;
            if (ReferenceEquals(ancestor, root)) return true;
            return Parent is not null && (ReferenceEquals(Parent.Scope, ancestor) || Parent.IsDescendantOf(ancestor, root));
        }
    }
}
