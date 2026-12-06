using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Display;
using Laveyana.Maui.UI.Windowing;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Manages page scopes, page components, and visual work for a workspace navigation presenter.</summary>
public sealed class UiPageLifecyclePresenter : IUiNavigationPresenter
{
    private readonly UiWorkspaceWindow _workspace;
    private readonly IUiDispatcher _owner;
    private readonly UiWorkspaceNavigationPresenter _visual;
    private readonly Func<UiPageAddress, UiPageDefinition> _pages;
    private readonly UiPageCacheOptions _options;
    private readonly bool _tracksWindowVisibility;
    private readonly Dictionary<Guid, Entry> _entries = [];
    private readonly Lazy<Task> _shutdown;
    private UiNavigationSnapshot? _history;
    private Entry? _active;
    private long _access;
    private bool _sectionVisible = true;
    private bool _disposed;

    /// <summary>Creates a lifecycle-aware workspace presenter with independent page scopes.</summary>
    public UiPageLifecyclePresenter(UiWorkspaceWindow workspace, ContentView outlet, IUiDispatcher owner,
        Func<UiPageAddress, UiPageDefinition> pages, UiPageCacheOptions? options = null, UiVisibilityState? visibility = null,
        Func<UiNavigationPresentation, CancellationToken, ValueTask<bool>>? confirm = null)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
        _options = options ?? new();
        ArgumentOutOfRangeException.ThrowIfNegative(_options.CachedPages);
        ArgumentOutOfRangeException.ThrowIfNegative(_options.PersistentPages);
        _visual = new UiWorkspaceNavigationPresenter(workspace, outlet, owner,
            static _ => throw new InvalidOperationException("The page lifecycle owns this presentation."), confirm, ownsViews: false);
        Visibility = visibility ?? new UiVisibilityState();
        _tracksWindowVisibility = visibility is null;
        if (_tracksWindowVisibility)
        {
            Visibility.Update(active: true, visible: true);
            var window = workspace.Context.Window;
            window.Activated += OnWindowActivated;
            window.Deactivated += OnWindowDeactivated;
            window.Resumed += OnWindowResumed;
            window.Stopped += OnWindowStopped;
        }
        Visibility.RenderAvailabilityChanged += OnVisibility;
        _workspace.LayoutChanged += OnLayoutChanged;
        _shutdown = new(StopAsync);
    }

    /// <summary>Gets the window and display visibility source. Update it on the owning context.</summary>
    public UiVisibilityState Visibility { get; }

    /// <summary>Gets the active page instance on the owning context.</summary>
    public UiPageContext? ActivePage => _active?.Context;

    /// <summary>Gets the number of registered page contexts currently holding a resource scope.</summary>
    public int RetainedPageCount => _entries.Values.Count(static entry => entry.Context is not null);

    /// <summary>Gets the last visual callback or resource release failure.</summary>
    public UiError? LastCallbackError { get; private set; }

    /// <summary>Changes section visibility without changing the page's navigation lifecycle or cancelling its jobs.</summary>
    public void SetSectionVisible(bool visible)
    {
        VerifyAccess();
        _sectionVisible = visible;
        OnVisibility(Visibility.CanRender);
    }

    /// <summary>Releases inactive cached components. History restoration and persistent components stay available.</summary>
    public async ValueTask TrimAsync(CancellationToken cancellationToken = default)
    {
        var release = new List<object>();
        await _owner.InvokeAsync(() =>
        {
            VerifyAccess();
            Prune(memoryPressure: true, release);
        }, cancellationToken).ConfigureAwait(false);
        await ReleaseAsync(release).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<bool> CanLeaveAsync(UiNavigationPresentation transition, CancellationToken cancellationToken) =>
        _visual.CanLeaveAsync(transition, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation transition, CancellationToken cancellationToken)
    {
        Entry? page = null;
        var release = new List<object>();
        try
        {
            if (transition.Next is { } next)
            {
                await _owner.InvokeAsync(() =>
                {
                    VerifyAccess();
                    page = Acquire(next, transition.ProposedSnapshot?.Temporary?.Id == next.Id, release);
                }, cancellationToken).ConfigureAwait(false);
            }
            return new Transition(this, transition, page, _visual.PrepareManaged(page?.Context?.Presentation));
        }
        catch
        {
            await ReleaseAsync(release).ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => new(_shutdown.Value);

    private bool CanRender => _sectionVisible && Visibility.CanRender;

    private Entry Acquire(UiNavigationEntry navigation, bool temporary, List<object> release)
    {
        if (!_entries.TryGetValue(navigation.Id, out var entry))
        {
            var definition = _pages(navigation.Page) ?? throw new InvalidOperationException("The page has no lifecycle definition.");
            Validate(definition);
            bool persistent = !temporary && Parts(definition, UiPageRetention.Persistent) != PagePart.Page;
            entry = temporary ? null : FindRetired(navigation, definition);
            if (entry is null)
            {
                if (persistent && _entries.Values.Count(static item => item.Persistent) >= _options.PersistentPages)
                    throw new InvalidOperationException("The persistent page allowance is exhausted.");
                entry = new(navigation, definition, persistent, temporary);
            }
            else
            {
                _entries.Remove(entry.Navigation.Id);
                entry.Navigation = navigation;
                if (entry.Context is { } retained) retained.Entry = navigation;
            }
            _entries.Add(navigation.Id, entry);
        }

        var initialized = entry.Context?.InitializedParts ?? PagePart.Page;
        try
        {
            entry.Context ??= new(navigation, _workspace.Context.Scope.CreateChild(UiScopeKind.Page),
                entry.Definition, _owner, ReportException, _workspace.IsSectionVisible);
            entry.Context.EnsureComponents();
        }
        catch
        {
            entry.Context?.AbortPreparation(initialized, release);
            Prune(memoryPressure: false, release);
            throw;
        }
        entry.Pins++;
        entry.Access = ++_access;
        return entry;
    }

    private Entry? FindRetired(UiNavigationEntry requested, UiPageDefinition definition)
    {
        if (requested.Result is not null) return null;
        return _entries.Values.Where(item => item.Context is not null && item.Pins == 0 && !ReferenceEquals(item, _active) &&
                ReferenceEquals(item.Definition, definition) && item.Navigation.Page.Equals(requested.Page) && !InHistory(item.Navigation.Id))
            .OrderByDescending(static item => item.Access).FirstOrDefault();
    }

    private void Prune(bool memoryPressure, List<object> release)
    {
        var inactive = _entries.Values.Where(item => item.Pins == 0 && !ReferenceEquals(item, _active)).ToArray();
        foreach (var item in inactive)
        {
            var context = item.Context;
            if (context is null) continue;
            var parts = item.Temporary ? PagePart.Components : Parts(item.Definition, UiPageRetention.Transient);
            if (!InHistory(item.Navigation.Id)) parts |= Parts(item.Definition, UiPageRetention.KeepInHistory);
            context.Drop(parts, release);
        }

        var cached = inactive.Where(item => item.Context is { } context &&
            (context.InitializedParts & Parts(item.Definition, UiPageRetention.Cached)) != 0);
        foreach (var item in cached.OrderByDescending(static item => item.Access).Skip(memoryPressure ? 0 : _options.CachedPages))
            item.Context!.Drop(Parts(item.Definition, UiPageRetention.Cached), release);

        foreach (var item in inactive)
        {
            if (item.Context is { HasComponents: false } empty)
            {
                empty.Destroy(release);
                item.Context = null;
            }
            if (item.Context is null && !InHistory(item.Navigation.Id)) _entries.Remove(item.Navigation.Id);
        }
    }

    private bool InHistory(Guid id) =>
        _history?.Temporary?.Id == id || _history?.History.Any(entry => entry.Id == id) == true;

    private static PagePart Parts(UiPageDefinition definition, UiPageRetention retention)
    {
        var policy = definition.Retention;
        return (policy.State == retention ? PagePart.State : PagePart.Page) |
            (policy.ViewModel == retention ? PagePart.ViewModel : PagePart.Page) |
            (policy.View == retention ? PagePart.View : PagePart.Page);
    }

    private static void Validate(UiPageDefinition definition)
    {
        var policy = definition.Retention;
        if (policy is null || !Enum.IsDefined(policy.State) || !Enum.IsDefined(policy.ViewModel) || !Enum.IsDefined(policy.View))
            throw new InvalidOperationException("The page retention policy is invalid.");
        const UiPageComponentDependencies allowed = UiPageComponentDependencies.ViewModelUsesState |
            UiPageComponentDependencies.ViewUsesState | UiPageComponentDependencies.ViewUsesViewModel;
        if ((definition.Dependencies & ~allowed) != 0) throw new InvalidOperationException("The page dependencies are invalid.");
    }

    private void OnLayoutChanged(object? sender, UiWorkspaceLayoutPlan plan) => OnVisibility(Visibility.CanRender);

    private void OnVisibility(bool visible)
    {
        if (_disposed) return;
        VerifyAccess();
        _active?.Context?.UpdateVisibility(visible && _sectionVisible);
    }

    private void OnWindowActivated(object? sender, EventArgs args) => Visibility.Update(active: true);

    private void OnWindowDeactivated(object? sender, EventArgs args) => Visibility.Update(active: false);

    private void OnWindowResumed(object? sender, EventArgs args) => Visibility.Update(visible: true);

    private void OnWindowStopped(object? sender, EventArgs args) => Visibility.Update(visible: false);

    private void VerifyAccess()
    {
        if (_owner.IsDispatchRequired) throw new InvalidOperationException("Operate on page lifecycles on the owning context.");
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private void ReportException(Exception failure) =>
        LastCallbackError = new("page.lifecycle", string.IsNullOrWhiteSpace(failure.Message) ? "A page lifecycle callback failed." : failure.Message);

    private async ValueTask ReleaseAsync(List<object> resources)
    {
        foreach (var resource in resources)
        {
            try
            {
                if (resource is UiScope scope)
                {
                    await scope.DisposeAsync().ConfigureAwait(false);
                    continue;
                }

                ValueTask release = default;
                await _owner.InvokeAsync(() =>
                {
                    if (resource is IAsyncDisposable asynchronous) release = asynchronous.DisposeAsync();
                    else ((IDisposable)resource).Dispose();
                }).ConfigureAwait(false);
                await release.ConfigureAwait(false);
            }
            catch (Exception failure) { ReportException(failure); }
        }
    }

    private async Task StopAsync()
    {
        var release = new List<object>();
        await _owner.InvokeAsync(() =>
        {
            _disposed = true;
            Visibility.RenderAvailabilityChanged -= OnVisibility;
            _workspace.LayoutChanged -= OnLayoutChanged;
            if (_tracksWindowVisibility)
            {
                var window = _workspace.Context.Window;
                window.Activated -= OnWindowActivated;
                window.Deactivated -= OnWindowDeactivated;
                window.Resumed -= OnWindowResumed;
                window.Stopped -= OnWindowStopped;
            }
            _active?.Context?.MoveTo(UiPageLifecycleState.Deactivating, visible: false);
        }).ConfigureAwait(false);
        try { await _visual.DisposeAsync().ConfigureAwait(false); }
        finally
        {
            await _owner.InvokeAsync(() =>
            {
                foreach (var item in _entries.Values) item.Context?.Destroy(release);
                _entries.Clear();
                _active = null;
                _history = null;
            }).ConfigureAwait(false);
            await ReleaseAsync(release).ConfigureAwait(false);
        }
    }

    private sealed class Entry(UiNavigationEntry navigation, UiPageDefinition definition, bool persistent, bool temporary)
    {
        internal UiNavigationEntry Navigation = navigation;
        internal UiPageDefinition Definition { get; } = definition;
        internal bool Persistent { get; } = persistent;
        internal bool Temporary { get; } = temporary;
        internal UiPageContext? Context;
        internal UiPageRestoration? Restoration;
        internal int Pins;
        internal long Access;
    }

    private sealed class Transition(UiPageLifecyclePresenter host, UiNavigationPresentation change, Entry? next,
        IUiNavigationActivation visual) : IUiNavigationActivation
    {
        private Entry? _previous;
        private UiNavigationSnapshot? _previousHistory;
        private UiPageLifecycleState _nextState;
        private bool _began;

        public async ValueTask ApplyAsync(CancellationToken cancellationToken)
        {
            await host._owner.InvokeAsync(() =>
            {
                host.VerifyAccess();
                _previous = host._active;
                _previousHistory = host._history;
                _nextState = next?.Context?.Lifecycle ?? UiPageLifecycleState.Created;
                _began = true;
                var leaving = _previous?.Context;
                if (leaving?.RestorationTarget is { } target) _previous!.Restoration = target.CaptureRestoration();
                leaving?.MoveTo(UiPageLifecycleState.Deactivating, visible: false);
                next?.Context?.MoveTo(UiPageLifecycleState.Activating, visible: false);
            }, cancellationToken).ConfigureAwait(false);

            await visual.ApplyAsync(cancellationToken).ConfigureAwait(false);
            await host._owner.InvokeAsync(() =>
            {
                if (next?.Context is { } arriving && next.Restoration is { } snapshot && arriving.RestorationTarget is { } target)
                    target.Restore(snapshot);

                if (!ReferenceEquals(next, _previous))
                    _previous?.Context?.MoveTo(UiPageLifecycleState.Suspended, visible: false);
                host._active = next;
                host._history = change.ProposedSnapshot;
                next?.Context?.MoveTo(UiPageLifecycleState.Active, host.CanRender);
            }).ConfigureAwait(false);
        }

        public async ValueTask RollbackAsync()
        {
            try { await visual.RollbackAsync().ConfigureAwait(false); }
            finally
            {
                if (_began)
                {
                    await host._owner.InvokeAsync(() =>
                    {
                        if (!ReferenceEquals(next, _previous))
                            next?.Context?.MoveTo(_nextState, visible: false);
                        host._active = _previous;
                        host._history = _previousHistory;
                        _previous?.Context?.MoveTo(UiPageLifecycleState.Active, host.CanRender);
                    }).ConfigureAwait(false);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            try { await visual.DisposeAsync().ConfigureAwait(false); }
            finally
            {
                var release = new List<object>();
                await host._owner.InvokeAsync(() =>
                {
                    if (next is not null) next.Pins--;
                    host.Prune(memoryPressure: false, release);
                }).ConfigureAwait(false);
                await host.ReleaseAsync(release).ConfigureAwait(false);
            }
        }
    }
}
