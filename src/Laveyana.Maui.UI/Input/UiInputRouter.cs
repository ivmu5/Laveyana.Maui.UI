using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Navigation;

namespace Laveyana.Maui.UI.Input;

/// <summary>Identifies a command after resolving its platform or control binding.</summary>
public enum UiInputAction
{
    /// <summary>Dismisses the current layer or moves backward.</summary>
    Back,
    /// <summary>Moves forward in a retained history.</summary>
    Forward,
    /// <summary>Opens the configured home address.</summary>
    Home,
    /// <summary>Cancels a transient interaction such as a modal or an editor.</summary>
    Cancel,
    /// <summary>Refreshes the active page.</summary>
    Refresh,
    /// <summary>Opens a page address.</summary>
    Navigate,
    /// <summary>Replaces the current page.</summary>
    Replace,
    /// <summary>Resets history.</summary>
    Reset,
    /// <summary>Returns to a specified address.</summary>
    BackTo,
    /// <summary>Starts a scope.</summary>
    Start,
    /// <summary>Opens a typed result session through a scope.</summary>
    OpenForResult,
    /// <summary>Completes a typed result session through its handle.</summary>
    CompleteResult,
}

/// <summary>Identifies the origin of a navigation input.</summary>
public enum UiInputSource
{
    /// <summary>An application request.</summary>
    Programmatic,
    /// <summary>A navigation control or accessibility activation.</summary>
    Control,
    /// <summary>A mouse button.</summary>
    Mouse,
    /// <summary>A hardware keyboard.</summary>
    Keyboard,
    /// <summary>A system Back command without gesture progress.</summary>
    SystemBack,
    /// <summary>A completed predictive Back gesture.</summary>
    PredictiveBack,
}

/// <summary>Identifies a standard physical binding that can be remapped per window.</summary>
public enum UiInputGesture
{
    /// <summary>The first auxiliary mouse button.</summary>
    MouseBack,
    /// <summary>The second auxiliary mouse button.</summary>
    MouseForward,
    /// <summary>Left arrow with Alt held down.</summary>
    AltLeft,
    /// <summary>Right arrow with Alt held down.</summary>
    AltRight,
    /// <summary>The Escape key.</summary>
    Escape,
    /// <summary>The system Back action, including a committed system gesture.</summary>
    SystemBack,
}

/// <summary>Sets the order in which the router offers a request to its targets.</summary>
public enum UiInputLayer
{
    /// <summary>The top modal surface.</summary>
    Modal,
    /// <summary>An open overlay, popover, or contextual menu.</summary>
    Overlay,
    /// <summary>The current editor, input method, or focused control.</summary>
    Focus,
    /// <summary>An active child navigation scope.</summary>
    NestedScope,
    /// <summary>The main page navigation scope.</summary>
    PageScope,
    /// <summary>A workspace-specific command.</summary>
    Workspace,
    /// <summary>The configured Home action.</summary>
    Home,
    /// <summary>The platform's fallback.</summary>
    Platform,
}

/// <summary>Reports how a target responded to the input.</summary>
public enum UiInputStatus
{
    /// <summary>Continue to the next registered target.</summary>
    NotHandled,
    /// <summary>The operation was handled.</summary>
    Handled,
    /// <summary>The operation was cancelled, declined, or superseded.</summary>
    Cancelled,
    /// <summary>The operation failed.</summary>
    Failed,
}

/// <summary>Contains the resolved action and its origin.</summary>
public readonly record struct UiInputRequest(UiInputAction Action, UiInputSource Source = UiInputSource.Programmatic)
{
    /// <summary>Gets the physical binding, when known. Programmatic and accessibility commands may omit it.</summary>
    public UiInputGesture? Gesture { get; init; }
}

/// <summary>Contains the outcome of an input action and any modeled error.</summary>
public readonly record struct UiInputOutcome(UiInputStatus Status, UiError? Error = null)
{
    /// <summary>Gets the exact scope outcome, when a navigation scope handled the command.</summary>
    public UiNavigationOutcome? Navigation { get; init; }
}

/// <summary>Routes navigation input through the active surfaces of one window.</summary>
public sealed class UiInputRouter
{
    private readonly object _gate = new();
    private readonly List<Target> _targets = [];
    private readonly Func<UiInputGesture, UiInputAction?> _bindings;
    private UiNavigationService? _service;

    internal void AttachService(UiNavigationService service)
    {
        lock (_gate)
        {
            if (_service is not null) throw new InvalidOperationException("The input router already belongs to a navigation service.");
            _service = service;
        }
    }

    /// <summary>Creates a window router with standard or app-supplied gesture bindings.</summary>
    public UiInputRouter(IUiDispatcher owner, Func<UiInputGesture, UiInputAction?>? bindings = null)
    {
        Owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _bindings = bindings ?? DefaultBinding;
    }

    internal IUiDispatcher Owner { get; }

    /// <summary>Resolves a native gesture. A null result leaves the event to its platform.</summary>
    public UiInputAction? Resolve(UiInputGesture gesture) => _bindings(gesture);

    /// <summary>Returns the default action for a physical or system gesture.</summary>
    public static UiInputAction? DefaultBinding(UiInputGesture gesture) => gesture switch
    {
        UiInputGesture.MouseBack or UiInputGesture.AltLeft or UiInputGesture.SystemBack => UiInputAction.Back,
        UiInputGesture.MouseForward or UiInputGesture.AltRight => UiInputAction.Forward,
        UiInputGesture.Escape => UiInputAction.Back,
        _ => null,
    };

    /// <summary>Registers a target. Within one layer, the most recently registered target runs first.</summary>
    public IDisposable Register(UiInputLayer layer, Func<UiInputRequest, CancellationToken, ValueTask<UiInputOutcome>> handler)
        => RegisterCore(layer, handler, priority: 0);

    private IDisposable RegisterCore(UiInputLayer layer, Func<UiInputRequest, CancellationToken, ValueTask<UiInputOutcome>> handler, int priority)
    {
        if (!Enum.IsDefined(layer)) throw new ArgumentOutOfRangeException(nameof(layer));
        ArgumentNullException.ThrowIfNull(handler);
        var target = new Target(this, layer, handler, priority);
        lock (_gate) _targets.Add(target);
        return target;
    }

    /// <summary>Routes history, temporary-page cancellation, and refresh to an optionally selected scope.</summary>
    public IDisposable RegisterNavigation(UiInputLayer layer, UiNavigationScope scope, Func<bool>? isSelected = null)
    {
        return RegisterNavigationCore(layer, scope, isSelected, 0);
    }

    internal IDisposable RegisterNavigationCore(UiInputLayer layer, UiNavigationScope scope, Func<bool>? isSelected, int priority)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return RegisterCore(layer, (input, token) => scope.IsClosing || isSelected?.Invoke() == false
            ? ValueTask.FromResult(default(UiInputOutcome))
            : NavigateAsync(scope, input.Action, guardDeparture: layer == UiInputLayer.NestedScope, token), priority);
    }

    /// <summary>Routes explicit Home and exhausted Back requests to the configured home address.</summary>
    public IDisposable RegisterHome(UiNavigationScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Register(UiInputLayer.Home, async (input, token) => input.Action is UiInputAction.Back or UiInputAction.Home
            ? FromNavigation(await scope.ExecuteRoutedAsync(UiInputAction.Home, token).ConfigureAwait(false)) : default);
    }

    /// <summary>Offers an input to each active layer until a target handles, cancels, or fails it.</summary>
    public ValueTask<UiInputOutcome> RouteAsync(UiInputRequest input, CancellationToken cancellationToken = default) =>
        Volatile.Read(ref _service) is { } service ? service.RouteInputAsync(input, cancellationToken)
            : RouteCoreAsync(input, cancellationToken);

    internal async ValueTask<UiInputOutcome> RouteCoreAsync(UiInputRequest input, CancellationToken cancellationToken,
        UiInputLayer through = UiInputLayer.Platform)
    {
        if (!Enum.IsDefined(input.Action) || !Enum.IsDefined(input.Source) ||
            input.Gesture is { } gesture && !Enum.IsDefined(gesture)) throw new ArgumentOutOfRangeException(nameof(input));
        Target[] targets;
        lock (_gate) targets = _targets.AsEnumerable().Reverse().Where(target => target.Layer <= through)
            .OrderBy(target => target.Layer).ThenByDescending(target => target.Priority).ToArray();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var target in targets)
            {
                ValueTask<UiInputOutcome> result = default;
                await Owner.InvokeAsync(() =>
                {
                    if (target.Active) result = target.Handler(input, cancellationToken);
                }, cancellationToken).ConfigureAwait(false);
                var outcome = await result.ConfigureAwait(false);
                if (outcome.Status != UiInputStatus.NotHandled) return outcome;
                cancellationToken.ThrowIfCancellationRequested();
            }
            return default;
        }
        catch (OperationCanceledException) { return new(UiInputStatus.Cancelled); }
        catch (Exception failure)
        {
            return new(UiInputStatus.Failed, new("input.handler", string.IsNullOrWhiteSpace(failure.Message)
                ? "The input target failed." : failure.Message));
        }
    }

    private static async ValueTask<UiInputOutcome> NavigateAsync(UiNavigationScope scope, UiInputAction action,
        bool guardDeparture, CancellationToken token)
    {
        var operation = action is UiInputAction.Back or UiInputAction.Forward or UiInputAction.Cancel or UiInputAction.Refresh
            ? scope.ExecuteRoutedAsync(action, token) : null;
        var result = operation is null ? default : FromNavigation(await operation.ConfigureAwait(false));
        if (result.Status != UiInputStatus.NotHandled || !guardDeparture) return result;
        var departure = action switch
        {
            UiInputAction.Back => UiNavigationAction.Back,
            UiInputAction.Home => UiNavigationAction.Home,
            _ => (UiNavigationAction?)null,
        };
        return departure is { } intent ? FromNavigation(await scope.ConfirmDepartureAsync(intent, token).ConfigureAwait(false)) : result;
    }

    internal static UiInputOutcome FromNavigation(UiNavigationOutcome outcome) =>
        new UiInputOutcome(outcome.Status switch
        {
            UiNavigationStatus.NotHandled => UiInputStatus.NotHandled,
            UiNavigationStatus.Applied or UiNavigationStatus.Unchanged => UiInputStatus.Handled,
            UiNavigationStatus.Failed => UiInputStatus.Failed,
            _ => UiInputStatus.Cancelled,
        }, outcome.Error) { Navigation = outcome };

    private sealed class Target(UiInputRouter owner, UiInputLayer layer,
        Func<UiInputRequest, CancellationToken, ValueTask<UiInputOutcome>> handler, int priority) : IDisposable
    {
        private int _disposed;
        internal UiInputLayer Layer { get; } = layer;
        internal int Priority { get; } = priority;
        internal Func<UiInputRequest, CancellationToken, ValueTask<UiInputOutcome>> Handler { get; } = handler;
        internal bool Active => Volatile.Read(ref _disposed) == 0;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            lock (owner._gate) owner._targets.Remove(this);
        }
    }
}
