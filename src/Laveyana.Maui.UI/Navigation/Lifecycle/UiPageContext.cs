using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.Windowing;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Defines the components and retention of a page family.</summary>
public sealed class UiPageDefinition
{
    /// <summary>Creates a page definition with a view factory.</summary>
    public UiPageDefinition(Func<UiPageContext, UiNavigationView> createView) =>
        CreateView = createView ?? throw new ArgumentNullException(nameof(createView));

    /// <summary>Gets the optional state factory.</summary>
    public Func<UiPageContext, object?>? CreateState { get; init; }

    /// <summary>Gets the optional view-model factory.</summary>
    public Func<UiPageContext, object?>? CreateViewModel { get; init; }

    /// <summary>Gets the view and workspace options factory.</summary>
    public Func<UiPageContext, UiNavigationView> CreateView { get; }

    /// <summary>Gets the retention of each page component.</summary>
    public UiPageRetentionPolicy Retention { get; init; } = new();

    /// <summary>Gets explicit captured component dependencies. Releasing a dependency also releases its dependents.</summary>
    public UiPageComponentDependencies Dependencies { get; init; }

    /// <summary>Gets whether the page owns state disposal. Set false for DI-owned state.</summary>
    public bool OwnsState { get; init; } = true;

    /// <summary>Gets whether the page owns view-model disposal. Set false for a DI-owned view model.</summary>
    public bool OwnsViewModel { get; init; } = true;

    /// <summary>Gets whether the page owns view disposal. Set false for a DI-owned view.</summary>
    public bool OwnsView { get; init; } = true;

    /// <summary>Gets whether the factory's view model is automatically assigned as the view binding context.</summary>
    public bool BindsViewModel { get; init; } = true;
}

[Flags]
internal enum PagePart
{
    Page = 0,
    State = 1,
    ViewModel = 2,
    View = 4,
    Components = State | ViewModel | View,
}

/// <summary>Exposes the selected page's independent lifetime, components, and visual work.</summary>
public sealed class UiPageContext
{
    private readonly IUiDispatcher _owner;
    private readonly UiPageDefinition _definition;
    private readonly Action<Exception> _onError;
    private readonly Func<UiWorkspaceSlot, bool> _isSectionVisible;
    private bool _renderAvailable;
    private readonly List<Owned> _owned = [];
    private PagePart _creating;
    private PagePart _initialized;

    internal UiPageContext(UiNavigationEntry entry, UiScope scope, UiPageDefinition definition, IUiDispatcher owner, Action<Exception> onError,
        Func<UiWorkspaceSlot, bool> isSectionVisible)
    {
        Entry = entry;
        Scope = scope;
        _definition = definition;
        _owner = owner;
        _onError = onError;
        _isSectionVisible = isSectionVisible;
    }

    /// <summary>Gets the entry presented by this page context.</summary>
    public UiNavigationEntry Entry { get; internal set; }

    /// <summary>Gets the page scope for services, entity leases, and background jobs.</summary>
    public UiScope Scope { get; }

    /// <summary>Gets the lifecycle state.</summary>
    public UiPageLifecycleState Lifecycle { get; private set; }

    /// <summary>Gets whether managed visual work is currently active.</summary>
    public bool IsRendering { get; private set; }

    /// <summary>Gets the owned visual activities, including tracked subscriptions, on the window UI thread.</summary>
    public int VisualActivityCount => _owned.Count(static entry => entry.Resource is IUiPageVisualActivity);

    /// <summary>Gets the factory's current page state.</summary>
    public object? State { get; private set; }

    /// <summary>Gets the factory's current view model.</summary>
    public object? ViewModel { get; private set; }

    /// <summary>Gets the current view and appearance options.</summary>
    public UiNavigationView? Presentation { get; private set; }

    /// <summary>Occurs after a lifecycle state changes on the owner.</summary>
    public event EventHandler<UiPageLifecycleState>? LifecycleChanged;

    /// <summary>Releases a resource with the component being created or with the page scope.</summary>
    public T Own<T>(T resource) where T : class
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(resource);
        if (resource is not IDisposable && resource is not IAsyncDisposable)
            throw new ArgumentException("Page-owned resources must support disposal.", nameof(resource));
        AddOwned(resource);
        return resource;
    }

    /// <summary>Controls and disposes a visual activity with the current component or page.</summary>
    public void TrackVisual(IUiPageVisualActivity activity) => TrackVisual(UiWorkspaceSlots.Content, activity);

    /// <summary>Controls visual work according to the active page, window and specified section.</summary>
    public void TrackVisual(UiWorkspaceSlot slot, IUiPageVisualActivity activity)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(activity);
        Own(activity);
        var owned = _owned.First(item => ReferenceEquals(item.Resource, activity));
        owned.Slot = slot;
        AlignActivity(owned);
    }

    /// <summary>Tracks a state subscription with a particular section's visibility.</summary>
    public void TrackVisual(UiWorkspaceSlot slot, IUiStateSubscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        TrackVisual(slot, new VisualSubscription(subscription));
    }

    /// <summary>Suspends and resumes an observable subscription with page visibility.</summary>
    public void TrackVisual(IUiStateSubscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        TrackVisual(new VisualSubscription(subscription));
    }

    internal PagePart InitializedParts => _initialized;
    internal bool HasComponents => State is not null || ViewModel is not null || Presentation is not null;

    internal void EnsureComponents()
    {
        if (!Has(PagePart.State))
        {
            _creating = PagePart.State;
            State = _definition.CreateState?.Invoke(this);
            if (_definition.OwnsState) AddOwned(State);
            _initialized |= PagePart.State;
        }
        if (!Has(PagePart.ViewModel))
        {
            _creating = PagePart.ViewModel;
            ViewModel = _definition.CreateViewModel?.Invoke(this);
            if (ViewModel is not null && ReferenceEquals(State, ViewModel))
                throw new InvalidOperationException("Independently retained state and view models need different instances.");
            if (_definition.OwnsViewModel) AddOwned(ViewModel);
            _initialized |= PagePart.ViewModel;
        }
        if (!Has(PagePart.View))
        {
            _creating = PagePart.View;
            var presentation = _definition.CreateView(this);
            var options = presentation?.Options;
            // Claim all returned, unattached views before validation can reject one of them.
            if (_definition.OwnsView)
            {
                OwnCandidate(presentation?.View);
                if (options is not null)
                    foreach (var section in options.Sections.Values) OwnCandidate(section);
            }
            if (presentation?.View is not { } view) throw new InvalidOperationException("The page view factory returned no view.");
            if (view.Parent is not null) throw new InvalidOperationException("A new page view must be unattached.");
            if (ReferenceEquals(view, State) || ReferenceEquals(view, ViewModel))
                throw new InvalidOperationException("The view needs an independent instance.");
            if (options is not null)
                foreach (var section in options.Sections.Values)
                {
                    if (ReferenceEquals(section, view) || ReferenceEquals(section, State) || ReferenceEquals(section, ViewModel))
                        throw new InvalidOperationException("Page sections need independent instances.");
                    if (section.Parent is not null) throw new InvalidOperationException("A new page section must be unattached.");
                }
            Presentation = presentation with { Options = options?.Copy() };
            _initialized |= PagePart.View;
        }

        _creating = PagePart.Page;
        if (_definition.BindsViewModel && _definition.CreateViewModel is not null && Presentation is { } current)
        {
            current.View.BindingContext = ViewModel;
            if (current.Options is { } page)
                foreach (var section in page.Sections.Values) section.BindingContext = ViewModel;
        }
    }

    private void OwnCandidate(View? candidate)
    {
        if (candidate is { Parent: null } && !ReferenceEquals(candidate, State) && !ReferenceEquals(candidate, ViewModel))
            AddOwned(candidate);
    }

    internal void AbortPreparation(PagePart initialized, List<object> release)
    {
        var created = (_initialized | _creating) & ~initialized;
        _creating = PagePart.Page;
        Drop(created, release);
    }

    internal IUiPageRestorationTarget? RestorationTarget =>
        Presentation?.View as IUiPageRestorationTarget ?? ViewModel as IUiPageRestorationTarget ?? State as IUiPageRestorationTarget;

    internal void MoveTo(UiPageLifecycleState state, bool visible)
    {
        if (Lifecycle == state)
        {
            UpdateVisibility(visible);
            return;
        }

        Lifecycle = state;
        UpdateVisibility(visible);
        var handlers = LifecycleChanged?.GetInvocationList();
        if (handlers is null) return;
        foreach (EventHandler<UiPageLifecycleState> observer in handlers)
        {
            try { observer(this, state); }
            catch (Exception failure) { _onError(failure); }
        }
    }

    internal void UpdateVisibility(bool visible)
    {
        _renderAvailable = Lifecycle == UiPageLifecycleState.Active && visible;
        IsRendering = _renderAvailable && _isSectionVisible(UiWorkspaceSlots.Content);
        foreach (var item in _owned.ToArray())
            if (item.Resource is IUiPageVisualActivity) AlignActivity(item);
    }

    internal void Drop(PagePart parts, List<object> release)
    {
        var dependencies = _definition.Dependencies;
        if ((parts & PagePart.State) != 0)
        {
            if (dependencies.HasFlag(UiPageComponentDependencies.ViewModelUsesState)) parts |= PagePart.ViewModel;
            if (dependencies.HasFlag(UiPageComponentDependencies.ViewUsesState)) parts |= PagePart.View;
        }
        if ((parts & PagePart.ViewModel) != 0 && dependencies.HasFlag(UiPageComponentDependencies.ViewUsesViewModel))
            parts |= PagePart.View;

        if ((parts & (PagePart.ViewModel | PagePart.View)) != 0 && _definition.BindsViewModel &&
            _definition.CreateViewModel is not null && Presentation is { } current)
        {
            ClearBinding(current.View);
            if (current.Options is { } page)
                foreach (var section in page.Sections.Values) ClearBinding(section);
        }
        if ((parts & PagePart.View) != 0) Presentation = null;
        if ((parts & PagePart.ViewModel) != 0) ViewModel = null;
        if ((parts & PagePart.State) != 0) State = null;
        _initialized &= ~parts;
        for (int i = _owned.Count - 1; i >= 0; i--)
        {
            var item = _owned[i];
            if ((item.Part & parts) == 0) continue;
            release.Add(item.Resource);
            _owned.RemoveAt(i);
        }
    }

    internal void Destroy(List<object> release)
    {
        MoveTo(UiPageLifecycleState.Disposed, visible: false);
        LifecycleChanged = null;
        Drop(PagePart.Components, release);
        for (int i = _owned.Count - 1; i >= 0; i--) release.Add(_owned[i].Resource);
        _owned.Clear();
        release.Add(Scope);
    }

    private bool Has(PagePart part) => (_initialized & part) != 0;

    private void VerifyAccess()
    {
        if (_owner.IsDispatchRequired) throw new InvalidOperationException("Register page resources on the owning context.");
        ObjectDisposedException.ThrowIf(Lifecycle == UiPageLifecycleState.Disposed, this);
    }

    private void AddOwned(object? resource)
    {
        if (resource is not IDisposable && resource is not IAsyncDisposable) return;
        if (_owned.Any(item => ReferenceEquals(item.Resource, resource))) return;
        _owned.Add(new(_creating, resource));
    }

    private void ClearBinding(View view)
    {
        try { if (ReferenceEquals(view.BindingContext, ViewModel)) view.BindingContext = null; }
        catch (Exception failure) { _onError(failure); }
    }

    private void AlignActivity(Owned owned)
    {
        if (owned.Resource is not IUiPageVisualActivity activity) return;
        bool render = _renderAvailable && _isSectionVisible(owned.Slot ?? UiWorkspaceSlots.Content);
        if (owned.Rendering == render) return;
        try
        {
            if (render) activity.Resume();
            else activity.Suspend();
            owned.Rendering = render;
        }
        catch (Exception failure) { _onError(failure); }
    }

    private sealed record Owned(PagePart Part, object Resource)
    {
        internal UiWorkspaceSlot? Slot;
        internal bool? Rendering;
    }

    private sealed class VisualSubscription(IUiStateSubscription subscription) : IUiPageVisualActivity
    {
        public void Resume() => subscription.Resume();
        public void Suspend() => subscription.Suspend();
        public void Dispose() => subscription.Dispose();
    }
}
