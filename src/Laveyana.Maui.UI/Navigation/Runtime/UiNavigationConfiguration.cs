using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;

namespace Laveyana.Maui.UI.Navigation;

internal readonly record struct UiInputHoldBinding(UiInputAction Action, TimeSpan Duration);

/// <summary>Builds immutable navigation history options for a root or a named scope.</summary>
public sealed class UiNavigationScopeBuilder
{
    private UiPageAddress? _start, _home;
    private int _limit = 50;
    private UiNavigationMode _mode = UiNavigationMode.History;
    private UiNavigationReuse _reuse = UiNavigationReuse.SingleTop;
    private UiNavigationHomePolicy _homePolicy;

    /// <summary>Sets the initial page.</summary>
    public UiNavigationScopeBuilder StartWith(UiPageAddress page) { _start = page ?? throw new ArgumentNullException(nameof(page)); return this; }
    /// <summary>Sets the Home page.</summary>
    public UiNavigationScopeBuilder Home(UiPageAddress page) { _home = page ?? throw new ArgumentNullException(nameof(page)); return this; }
    /// <summary>Sets the maximum retained history entries.</summary>
    public UiNavigationScopeBuilder HistoryLimit(int limit) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit); _limit = limit; return this; }
    /// <summary>Retains back and forward history.</summary>
    public UiNavigationScopeBuilder UseHistory() { _mode = UiNavigationMode.History; return this; }
    /// <summary>Pops history entries on Back.</summary>
    public UiNavigationScopeBuilder UseStack() { _mode = UiNavigationMode.Stack; return this; }
    /// <summary>Retains only the selected entry.</summary>
    public UiNavigationScopeBuilder UseSelection() { _mode = UiNavigationMode.Selection; return this; }
    /// <summary>Sets the default entry reuse policy.</summary>
    public UiNavigationScopeBuilder Reuse(UiNavigationReuse reuse) { if (!Enum.IsDefined(reuse)) throw new ArgumentOutOfRangeException(nameof(reuse)); _reuse = reuse; return this; }
    /// <summary>Sets how Home modifies history.</summary>
    public UiNavigationScopeBuilder HomePolicy(UiNavigationHomePolicy policy) { if (!Enum.IsDefined(policy)) throw new ArgumentOutOfRangeException(nameof(policy)); _homePolicy = policy; return this; }

    internal UiNavigationOptions Build() => new()
    {
        StartPage = _start, HomePage = _home, HistoryLimit = _limit, Mode = _mode,
        Reuse = _reuse, HomePolicy = _homePolicy,
    };
}

/// <summary>Configures recognized gestures without coupling navigation to a particular device.</summary>
public sealed class UiNavigationInputBuilder
{
    private readonly Dictionary<UiInputGesture, UiInputAction?> _bindings = [];
    private readonly Dictionary<UiInputGesture, UiInputHoldBinding?> _holds = [];

    /// <summary>Maps a gesture to a relative command, or null to leave it to the platform.</summary>
    public UiNavigationInputBuilder Bind(UiInputGesture gesture, UiInputAction? action)
    {
        ValidateGesture(gesture);
        if (action is { } selected) ValidateAction(selected);
        _bindings[gesture] = action;
        return this;
    }

    /// <summary>Maps a physical hold to one relative command. Escape and system gestures never start a hold timer.</summary>
    public UiNavigationInputBuilder Hold(UiInputGesture gesture, UiInputAction action, TimeSpan duration)
    {
        ValidateGesture(gesture);
        ValidateAction(action);
        if (gesture is UiInputGesture.Escape or UiInputGesture.SystemBack) throw new ArgumentException("This gesture does not support a hold.", nameof(gesture));
        if (duration <= TimeSpan.Zero || duration.TotalMilliseconds > uint.MaxValue - 1) throw new ArgumentOutOfRangeException(nameof(duration));
        _holds[gesture] = new UiInputHoldBinding(action, duration);
        return this;
    }

    /// <summary>Disables the default hold behavior for a physical gesture.</summary>
    public UiNavigationInputBuilder DisableHold(UiInputGesture gesture)
    {
        ValidateGesture(gesture);
        _holds[gesture] = null;
        return this;
    }

    internal (Dictionary<UiInputGesture, UiInputAction?> Bindings, Dictionary<UiInputGesture, UiInputHoldBinding?> Holds) Build() =>
        (new(_bindings), new(_holds));

    private static void ValidateGesture(UiInputGesture gesture)
    {
        if (!Enum.IsDefined(gesture)) throw new ArgumentOutOfRangeException(nameof(gesture));
    }

    private static void ValidateAction(UiInputAction action)
    {
        if (action is not (UiInputAction.Back or UiInputAction.Forward or UiInputAction.Home or UiInputAction.Cancel or UiInputAction.Refresh))
            throw new ArgumentException("A hardware binding must be a relative navigation command.", nameof(action));
    }
}

/// <summary>Builds a reusable definition for independent window navigation instances.</summary>
public sealed class UiNavigationConfigurationBuilder
{
    private readonly UiNavigationScopeBuilder _root = new();
    private readonly UiNavigationInputBuilder _input = new();
    private readonly Dictionary<UiKey<UiNavigationScope>, UiNavigationOptions> _scopes = [];
    private int _capacity = 64;
    private bool _supersede = true;

    /// <summary>Configures the root history.</summary>
    public UiNavigationConfigurationBuilder Root(Action<UiNavigationScopeBuilder> configure)
    { ArgumentNullException.ThrowIfNull(configure); configure(_root); return this; }

    /// <summary>Configures device bindings and hold behavior.</summary>
    public UiNavigationConfigurationBuilder Input(Action<UiNavigationInputBuilder> configure)
    { ArgumentNullException.ThrowIfNull(configure); configure(_input); return this; }

    /// <summary>Defines defaults for a named child scope.</summary>
    public UiNavigationConfigurationBuilder Scope(UiKey<UiNavigationScope> key, Action<UiNavigationScopeBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(configure);
        var scope = new UiNavigationScopeBuilder();
        configure(scope);
        if (!_scopes.TryAdd(key, scope.Build())) throw new ArgumentException("Duplicate scope key.", nameof(key));
        return this;
    }

    /// <summary>Sets the maximum number of outstanding commands per window.</summary>
    public UiNavigationConfigurationBuilder Capacity(int capacity)
    { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity); _capacity = capacity; return this; }

    /// <summary>Controls whether adjacent pending Navigate requests are superseded.</summary>
    public UiNavigationConfigurationBuilder SupersedePendingNavigations(bool enabled)
    { _supersede = enabled; return this; }

    /// <summary>Captures the current immutable configuration.</summary>
    public UiNavigationConfiguration Build()
    {
        var (bindings, holds) = _input.Build();
        return new(_root.Build(), new() { Capacity = _capacity, SupersedePendingNavigations = _supersede },
            new(_scopes), bindings, holds);
    }
}

/// <summary>Reusable navigation defaults. Creates new histories and routers for each window.</summary>
public sealed class UiNavigationConfiguration
{
    private readonly Dictionary<UiKey<UiNavigationScope>, UiNavigationOptions> _scopes;
    private readonly Dictionary<UiInputGesture, UiInputAction?> _bindings;
    private readonly Dictionary<UiInputGesture, UiInputHoldBinding?> _holds;

    internal UiNavigationConfiguration(UiNavigationOptions root, UiNavigationServiceOptions service,
        Dictionary<UiKey<UiNavigationScope>, UiNavigationOptions> scopes,
        Dictionary<UiInputGesture, UiInputAction?> bindings, Dictionary<UiInputGesture, UiInputHoldBinding?> holds)
        => (Root, Service, _scopes, _bindings, _holds) = (root, service, scopes, bindings, holds);

    /// <summary>Gets the root scope defaults.</summary>
    public UiNavigationOptions Root { get; }
    /// <summary>Gets the command coordinator defaults.</summary>
    public UiNavigationServiceOptions Service { get; }

    internal UiNavigationOptions? OptionsFor(UiKey<UiNavigationScope> key) => _scopes.GetValueOrDefault(key);

    /// <summary>Creates a new router for an independent window.</summary>
    public UiInputRouter CreateInputRouter(IUiDispatcher owner) => new(owner, Resolve, ResolveHold);

    /// <summary>Creates a service with a fresh root and the configured scope defaults.</summary>
    public UiNavigationService CreateService(UiInputRouter input, IUiNavigationPresenter presenter,
        CancellationToken ownerStopping = default) =>
        new(input, new UiNavigationScope(presenter, Root), Service, ownerStopping, this);

    private UiInputAction? Resolve(UiInputGesture gesture) =>
        _bindings.TryGetValue(gesture, out var action) ? action : UiInputRouter.DefaultBinding(gesture);

    private UiInputHoldBinding? ResolveHold(UiInputGesture gesture) =>
        _holds.TryGetValue(gesture, out var hold) ? hold :
            Resolve(gesture) == UiInputAction.Back ? new UiInputHoldBinding(UiInputAction.Home, TimeSpan.FromMilliseconds(600)) : null;
}
