using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Composes a selection scope with a separate navigation scope for each tab.</summary>
public sealed class UiNavigationTabs : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly UiNavigationScope _selection;
    private readonly UiNavigationService? _service;
    private readonly UiKey<UiNavigationScope>? _key;
    private readonly Dictionary<UiPageAddress, UiNavigationScope> _tabs = [];

    /// <summary>Creates a tab group with a presenter for the selected tab.</summary>
    public UiNavigationTabs(IUiNavigationPresenter presenter) => _selection = new(presenter, new() { Mode = UiNavigationMode.Selection });

    /// <summary>Registers a managed tab selection as a named scope under the window service.</summary>
    public UiNavigationTabs(UiNavigationService service, UiKey<UiNavigationScope> key, IUiNavigationPresenter presenter,
        Func<bool> isSelected, UiKey<UiNavigationScope>? parent = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _key = key ?? throw new ArgumentNullException(nameof(key));
        _selection = service.CreateScope(key, presenter, isSelected, new() { Mode = UiNavigationMode.Selection }, parent);
    }

    /// <summary>Gets the committed selection.</summary>
    public UiNavigationSnapshot Selection => _selection.Snapshot;

    /// <summary>Gets the independent navigation scope of the selected tab.</summary>
    public UiNavigationScope? ActiveScope
    {
        get
        {
            lock (_gate) return Selection.Current is { } entry ? _tabs.GetValueOrDefault(entry.Page) : null;
        }
    }

    /// <summary>Registers a tab with its own presenter and history.</summary>
    public UiNavigationScope Add(UiPageAddress address, IUiNavigationPresenter presenter, UiNavigationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        lock (_gate)
        {
            if (_tabs.ContainsKey(address)) throw new ArgumentException("The tab address is already registered.", nameof(address));
            var scope = _service is null ? _selection.CreateChild(presenter, options)
                : _service.CreateScope(new UiKey<UiNavigationScope>($"{_key!.Name}.tab.{Guid.NewGuid():N}"), presenter,
                    () => Selection.Current?.Page.Equals(address) == true, options, _key);
            _tabs.Add(address, scope);
            return scope;
        }
    }

    /// <summary>Changes the selected tab without changing any tab's own history.</summary>
    public Task<UiNavigationOutcome> SelectAsync(UiPageAddress address, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        lock (_gate)
        {
            if (!_tabs.ContainsKey(address))
                return Task.FromResult(new UiNavigationOutcome(UiNavigationStatus.NotHandled, Selection));
        }
        return _selection.NavigateAsync(address, cancellationToken: cancellationToken);
    }

    /// <summary>Requests non-joining shutdown of the selection and all tab scopes.</summary>
    public void RequestStop() => _selection.RequestStop();

    /// <summary>Closes the selection presenter and all tab scopes.</summary>
    public async ValueTask DisposeAsync()
    {
        UiNavigationScope.VerifyExternalJoin();
        try { await _selection.DisposeAsync().ConfigureAwait(false); }
        finally { lock (_gate) _tabs.Clear(); }
    }
}
