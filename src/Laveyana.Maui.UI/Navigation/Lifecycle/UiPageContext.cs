using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.State;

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
    private readonly List<Owned> _owned = [];
    private PagePart _creating;
    private PagePart _initialized;

    internal UiPageContext(UiNavigationEntry entry, UiScope scope, UiPageDefinition definition, IUiDispatcher owner, Action<Exception> onError)
    {
        Entry = entry;
        Scope = scope;
        _definition = definition;
        _owner = owner;
        _onError = onError;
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
    public void TrackVisual(IUiPageVisualActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        Own(activity);
        AlignActivity(activity, IsRendering);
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
            if (presentation?.View is not { } view) throw new InvalidOperationException("The page view factory returned no view.");
            if (view.Parent is not null) throw new InvalidOperationException("A new page view must be unattached.");
            if (ReferenceEquals(view, State) || ReferenceEquals(view, ViewModel))
                throw new InvalidOperationException("The view needs an independent instance.");
            Presentation = presentation;
            if (_definition.OwnsView) AddOwned(view);
            _initialized |= PagePart.View;
        }

        _creating = PagePart.Page;
        if (_definition.BindsViewModel && _definition.CreateViewModel is not null && Presentation is { } current)
            current.View.BindingContext = ViewModel;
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
        bool render = Lifecycle == UiPageLifecycleState.Active && visible;
        if (IsRendering == render) return;
        IsRendering = render;
        var activities = _owned.Select(static item => item.Resource).OfType<IUiPageVisualActivity>().ToArray();
        foreach (var activity in activities) AlignActivity(activity, render);
    }

    internal void Drop(PagePart parts, List<object> release)
    {
        if ((parts & (PagePart.ViewModel | PagePart.View)) != 0 && _definition.BindsViewModel && _definition.CreateViewModel is not null &&
            Presentation is { } current && ReferenceEquals(current.View.BindingContext, ViewModel))
        {
            try { current.View.BindingContext = null; }
            catch (Exception failure) { _onError(failure); }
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

    private void AlignActivity(IUiPageVisualActivity activity, bool render)
    {
        try
        {
            if (render) activity.Resume();
            else activity.Suspend();
        }
        catch (Exception failure) { _onError(failure); }
    }

    private sealed record Owned(PagePart Part, object Resource);

    private sealed class VisualSubscription(IUiStateSubscription subscription) : IUiPageVisualActivity
    {
        public void Resume() => subscription.Resume();
        public void Suspend() => subscription.Suspend();
        public void Dispose() => subscription.Dispose();
    }
}
