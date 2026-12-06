using System.Diagnostics;
using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Dispatching;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Notifications;
using Laveyana.Maui.UI.Overlays;
using Laveyana.Maui.UI.Themes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;

namespace Laveyana.Maui.UI.Windowing;

/// <summary>Provides the native MAUI window and its scoped services to a workspace view factory.</summary>
public sealed class UiWorkspaceServices
{
    internal UiWorkspaceServices(Window window, UiScope scope) => (Window, Scope) = (window, scope);

    /// <summary>Gets the window owned by the workspace.</summary>
    public Window Window { get; }

    /// <summary>Gets the UI scope closed when the workspace closes.</summary>
    public UiScope Scope { get; }

    /// <summary>Gets the service provider for this window's scope.</summary>
    public IServiceProvider Services => Scope.Services;
}

/// <summary>Creates independent workspace hosts from a shared definition.</summary>
public sealed class UiWorkspaceFactory
{
    private readonly UiWorkspaceDefinition _definition;

    /// <summary>Creates a factory for the shared workspace definition.</summary>
    public UiWorkspaceFactory(UiWorkspaceDefinition definition) =>
        _definition = definition ?? throw new ArgumentNullException(nameof(definition));

    /// <summary>Attaches a workspace to an empty ContentPage and creates its window scope.</summary>
    public UiWorkspaceWindow Attach(Window window, UiScope parent, IUiDispatcher? owner = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(parent);
        if (window.Page is not ContentPage { Content: null } page)
            throw new ArgumentException("A workspace needs a window with an empty ContentPage.", nameof(window));
        owner ??= new MauiUiDispatcher(window.Dispatcher);
        if (owner.IsDispatchRequired) throw new InvalidOperationException("Attach the workspace on its window dispatcher.");
        var host = new UiWorkspaceWindow(_definition, window, page, owner, parent.CreateChild(UiScopeKind.Window));
        try { host.Attach(); }
        catch
        {
            host.CloseFromWindow();
            throw;
        }
        return host;
    }
}

/// <summary>Owns the adaptive workspace and scoped instances for a MAUI window.</summary>
public sealed class UiWorkspaceWindow : IAsyncDisposable
{
    private readonly UiWorkspaceDefinition _definition;
    private readonly ContentPage _page;
    private readonly IUiDispatcher _owner;
    private readonly WorkspaceApplier _layout = new();
    private readonly Lazy<Task> _shutdown;
    private string? _titleBeforeOverride;
    private UiError? _titleFault;
    private UiWorkspacePageOptions? _pageOptions;
    private UiWorkspaceViewport? _viewport;
    private UiOverlayHost? _overlays;
    private UiNavigationService? _navigation;
    private UiNotificationHost? _notifications;
    private Grid? _notificationSurface;
    private UiAnimationCoordinator? _animations;
    private IUiPageVisualActivity? _notificationFrames;
    private UiThemeManager? _theme;
    private TaskCompletionSource? _renderEnded;
    private bool _rendering;
    private volatile bool _closing;
    private bool _closed;

    internal UiWorkspaceWindow(UiWorkspaceDefinition definition, Window window, ContentPage page, IUiDispatcher owner, UiScope scope)
    {
        _definition = definition;
        _page = page;
        _owner = owner;
        Context = new(window, scope);
        _shutdown = new(StopAsync);
    }

    /// <summary>Gets the window-owned service context.</summary>
    public UiWorkspaceServices Context { get; }

    /// <summary>Gets the workspace layout attached to the content page.</summary>
    public Grid Root => _layout.Root;

    /// <summary>Gets the last successfully applied layout for this window.</summary>
    public UiWorkspaceLayoutPlan? CurrentLayout { get; private set; }

    /// <summary>Gets the last automatic layout or window shutdown error, when present.</summary>
    public UiError? LastError { get; private set; }

    /// <summary>Occurs after a successful layout commit, on the window dispatcher.</summary>
    public event EventHandler<UiWorkspaceLayoutPlan>? LayoutChanged;

    /// <summary>Applies a theme to this workspace, including its menus and notifications.</summary>
    public UiThemeManager UseTheme(UiThemeSettings? settings = null)
    {
        VerifyAccess();
        if (_theme is { } existing)
        {
            if (settings is not null) existing.Apply(settings);
            return existing;
        }
        var theme = new UiThemeManager(settings ?? Context.Services.GetService<UiThemeManager>()?.Settings);
        theme.AttachScope(Root, systemThemeSource: Context.Window.Parent as Application);
        return _theme = theme;
    }

    /// <summary>Enables a shared frame source for this workspace. The default uses the window dispatcher timer.</summary>
    public UiAnimationCoordinator UseAnimations(Func<Action<double>, IDisposable>? startFrames = null, UiMotionSettings? settings = null)
    {
        VerifyAccess();
        if (_animations is { } existing)
        {
            if (settings is not null) existing.Configure(settings);
            return existing;
        }

        var window = Context.Window;
        _animations = new(_owner, startFrames ?? (draw => new DispatcherFrames(window.Dispatcher, draw)), settings);
        window.Activated += OnWindowActivated;
        window.Deactivated += OnWindowDeactivated;
        window.Resumed += OnWindowResumed;
        window.Stopped += OnWindowStopped;
        return _animations;
    }

    /// <summary>Attaches the window-owned navigation coordinator. Use the returned Input for all native adapters and controls.</summary>
    public UiNavigationService UseNavigation(UiNavigationScope root, UiInputRouter? input = null, UiNavigationServiceOptions? options = null)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(root);
        if (_navigation is { } existing)
        {
            if (!ReferenceEquals(existing.Root, root) || input is not null && !ReferenceEquals(existing.Input, input))
                throw new InvalidOperationException("The workspace already owns another navigation service.");
            return existing;
        }
        input ??= _overlays?.Router ?? new UiInputRouter(_owner);
        if (_overlays is { } overlays && !ReferenceEquals(overlays.Router, input))
            throw new InvalidOperationException("Navigation must use the existing overlay router.");
        if (!ReferenceEquals(input.Owner, _owner))
            throw new ArgumentException("Navigation must use the workspace dispatcher.", nameof(input));
        return _navigation = new UiNavigationService(input, root, options, Context.Scope.Stopping);
    }

    /// <summary>Creates window navigation using the configuration registered in MauiProgram.</summary>
    public UiNavigationService UseNavigation(IUiNavigationPresenter presenter, UiInputRouter? input = null)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(presenter);
        if (_navigation is not null) throw new InvalidOperationException("The workspace already owns navigation.");
        var configuration = Context.Services.GetService<UiNavigationConfiguration>() ?? new UiNavigationConfigurationBuilder().Build();
        input ??= _overlays?.Router ?? configuration.CreateInputRouter(_owner);
        if (!ReferenceEquals(input.Owner, _owner) || _overlays is { } overlays && !ReferenceEquals(overlays.Router, input))
            throw new ArgumentException("Use the workspace dispatcher and its overlay router.", nameof(input));
        return _navigation = configuration.CreateService(input, presenter, Context.Scope.Stopping);
    }

    /// <summary>Gets the coordinated navigation service, if enabled.</summary>
    public UiNavigationService? Navigation => _navigation;

    /// <summary>Enables overlays using the coordinated navigation service's input.</summary>
    public UiOverlayHost UseOverlays() => UseOverlays(_navigation?.Input
        ?? throw new InvalidOperationException("Enable window navigation first."));

    /// <summary>Enables the shared overlay stack for this window and its input router.</summary>
    public UiOverlayHost UseOverlays(UiInputRouter input)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(input);
        if (_navigation is { } navigation && !ReferenceEquals(navigation.Input, input))
            throw new InvalidOperationException("Use the window navigation service's router.");
        if (_overlays is { } existing)
        {
            if (!ReferenceEquals(existing.Router, input))
                throw new InvalidOperationException("The workspace already uses a different input router.");
            return existing;
        }
        var host = new UiOverlayHost(Root, _owner, input, _layout.SetHostedModal, _layout.IsInModalLayer, SetAppearance);
        _layout.AttachSurface(host.OverlayLayer, UiWorkspaceLayer.Overlay, 2);
        _layout.AttachSurface(host.ModalLayer, UiWorkspaceLayer.Modal, 1);
        return _overlays = host;
    }

    /// <summary>Enables notification cards and a compact operation rail owned by this window.</summary>
    public UiNotificationHost UseNotifications(UiNotificationStyle? style = null, Func<double>? topInset = null,
        Action? onFrameDemandChanged = null)
    {
        VerifyAccess();
        if (_notifications is { } existing) return existing;
        style ??= new() { SplitNotificationFlow = true };
        var surface = new Grid();
        var animations = _animations;
        Action? frameDemand = onFrameDemandChanged ?? (animations is null ? null : SyncNotificationFrames);
        var host = frameDemand is null ? new UiNotificationHost(surface, style, topInset)
            : new UiNotificationHost(surface, style, topInset, frameDemand);
        host.SetCompactRailInset(CurrentLayout?.Plan.CompactRailInset ?? 12);
        _layout.AttachSurface(surface, UiWorkspaceLayer.Overlay, 1);
        _notificationSurface = surface;
        _notifications = host;
        if (animations is not null && onFrameDemandChanged is null)
        {
            _notificationFrames = animations.TrackFrames(frame => host.AdvanceDisplayFrame(frame.Timestamp), visible: false);
            animations.Visibility.RenderAvailabilityChanged += OnNotificationVisibility;
            animations.MotionPreferenceChanged += host.SetReducedMotion;
            host.SetReducedMotion(animations.ReducesMotion);
            host.PauseDisplayFrames(!animations.Visibility.CanRender);
        }
        return host;
    }

    internal void AnimateAppearance(VisualElement view) => _animations?.AnimateAppearance(view);
    internal void FinishAppearance(VisualElement view) => _animations?.StopAppearance(view, settle: true);

    private void SetAppearance(VisualElement view, bool shown)
    {
        if (shown) AnimateAppearance(view);
        else _animations?.StopAppearance(view, settle: false);
    }

    private void SyncNotificationFrames()
    {
        if (_notifications?.NeedsDisplayFrames == true) _notificationFrames?.Resume();
        else _notificationFrames?.Suspend();
    }

    private void OnNotificationVisibility(bool visible) => _notifications?.PauseDisplayFrames(!visible);
    private void OnWindowActivated(object? sender, EventArgs args) => _animations?.Visibility.Update(active: true);
    private void OnWindowDeactivated(object? sender, EventArgs args) => _animations?.Visibility.Update(active: false);
    private void OnWindowResumed(object? sender, EventArgs args) => _animations?.Visibility.Update(visible: true);
    private void OnWindowStopped(object? sender, EventArgs args) => _animations?.Visibility.Update(visible: false);

    /// <summary>Gets an already created slot view, including a detached one.</summary>
    public TView? FindView<TView>(UiWorkspaceSlot<TView> slot) where TView : View
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(slot);
        if (_pageOptions?.TryGetSection(slot, out var supplied) == true) return (TView)supplied!;
        return _layout.Find(slot);
    }

    /// <summary>Gets whether a slot is presented and visible in the last applied layout.</summary>
    public bool IsSectionVisible(UiWorkspaceSlot slot)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(slot);
        return CurrentLayout is null || _layout.IsVisible(slot);
    }

    /// <summary>Applies a new measured client area using the current page options.</summary>
    public UiResult<UiWorkspaceLayoutPlan> Resize(UiWorkspaceViewport viewport)
    {
        VerifyAccess();
        return Render(viewport, _pageOptions);
    }

    /// <summary>Applies page-specific overrides, or queues them until the first client measurement.</summary>
    public UiResult<UiWorkspaceLayoutPlan?> SetPage(UiWorkspacePageOptions? options)
    {
        // Allow the owned presenter to detach page sections during ordered window shutdown.
        if (options is not null || !_closing || _navigation is null) VerifyAccess();
        else
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (_owner.IsDispatchRequired) throw new InvalidOperationException("Update the workspace on its window dispatcher.");
        }
        if (_rendering) return UiResult<UiWorkspaceLayoutPlan?>.Failure(new UiError("workspace.busy", "The workspace is applying a layout."));
        var copy = options?.Copy();
        if (_viewport is { } viewport)
        {
            var rendered = Render(viewport, copy);
            return rendered.TryGetValue(out var plan) ? UiResult<UiWorkspaceLayoutPlan?>.Success(plan)
                : UiResult<UiWorkspaceLayoutPlan?>.Failure(rendered.Error!);
        }

        _rendering = true;
        LastError = null;
        try
        {
            _definition.ValidatePage(copy);
            var previous = _pageOptions;
            _pageOptions = copy;
            ApplyTitle(previous, copy);
            return UiResult<UiWorkspaceLayoutPlan?>.Success(null);
        }
        catch (Exception failure)
        {
            return UiResult<UiWorkspaceLayoutPlan?>.Failure(Error("workspace.page", failure));
        }
        finally { EndRender(); }
    }

    /// <summary>Detaches the workspace and disposes its window scope.</summary>
    public ValueTask DisposeAsync() => new(_shutdown.Value);

    internal void Attach()
    {
        _page.Content = Root;
        Root.SizeChanged += OnSizeChanged;
        Context.Window.Destroying += OnDestroying;
    }

    internal async void CloseFromWindow()
    {
        try { await DisposeAsync(); }
        catch (Exception failure) { LastError = Error("workspace.shutdown", failure); }
    }

    private UiResult<UiWorkspaceLayoutPlan> Render(UiWorkspaceViewport viewport, UiWorkspacePageOptions? options)
    {
        if (_rendering) return UiResult<UiWorkspaceLayoutPlan>.Failure(new UiError("workspace.busy", "The workspace is applying a layout."));
        _rendering = true;
        LastError = null;
        try
        {
            _overlays?.SuspendPlacement(true);
            var plan = _definition.Resolve(viewport, options);
            var previous = _pageOptions;
            _layout.Apply(plan.Plan, slot => _definition.CreateView(slot, Context), static () => { },
                _animations is null ? null : SetAppearance, options?.Sections, ReportPostCommit);
            CurrentLayout = plan;
            _viewport = viewport;
            _pageOptions = options;
            // Native title changes and presentation callbacks are not part of the layout transaction.
            ApplyTitle(previous, options);
            // Presentation callbacks cannot change the outcome of an already committed layout.
            try { _notifications?.SetCompactRailInset(plan.Plan.CompactRailInset); }
            catch (Exception failure) { ReportPostCommit(failure); }
            if (LayoutChanged is { } handlers)
                foreach (EventHandler<UiWorkspaceLayoutPlan> handler in handlers.GetInvocationList())
                    try { handler(this, plan); }
                    catch (Exception failure) { ReportPostCommit(failure); }
            return UiResult<UiWorkspaceLayoutPlan>.Success(plan);
        }
        catch (Exception failure)
        {
            return UiResult<UiWorkspaceLayoutPlan>.Failure(Error("workspace.layout", failure));
        }
        finally
        {
            try { _overlays?.SuspendPlacement(false); }
            catch (Exception failure) { ReportPostCommit(failure); }
            EndRender();
        }
    }

    private void ReportPostCommit(Exception failure) => LastError = Error("workspace.presentation", failure);

    private void ApplyTitle(UiWorkspacePageOptions? previous, UiWorkspacePageOptions? next)
    {
        if (previous?.Title is null && next?.Title is null)
        {
            if (_titleFault is not null) LastError = _titleFault;
            return;
        }

        // MAUI's BindableObject invokes external callbacks synchronously. An exception can
        // leave its private setter state poisoned. Never rely on writing the old value back
        // as part of a layout rollback, or repeatedly queue writes to a broken property.
        try
        {
            if (previous?.Title is null) _titleBeforeOverride = Context.Window.Title;
            TrySetTitle(next?.Title ?? _titleBeforeOverride);
        }
        catch (Exception failure) { RecordTitleFault(failure); }
    }

    private void TrySetTitle(string? title)
    {
        if (_titleFault is not null)
        {
            LastError = _titleFault;
            return;
        }

        try
        {
            if (Context.Window.Title != title) Context.Window.Title = title;
            if (Context.Window.Title != title)
                throw new InvalidOperationException("The native window did not accept the requested title.");
        }
        catch (Exception failure) { RecordTitleFault(failure); }
    }

    private void RecordTitleFault(Exception failure)
    {
        _titleFault = Error("workspace.title", failure);
        LastError = _titleFault;
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_closing || _closed, this);
        if (_owner.IsDispatchRequired) throw new InvalidOperationException("Update the workspace on its window dispatcher.");
    }

    private void OnSizeChanged(object? sender, EventArgs args)
    {
        if (_closing || _closed || _rendering || Root.Width <= 0 || Root.Height <= 0) return;
        try
        {
            var device = DeviceInfo.Current;
            var result = Resize(new(Root.Width, Root.Height, device.Platform, device.Idiom));
            if (result.Error is { } error) LastError = error;
        }
        catch (Exception failure) { LastError = Error("workspace.resize", failure); }
    }

    private void OnDestroying(object? sender, EventArgs args) => CloseFromWindow();

    private async Task StopAsync()
    {
        _closing = true;
        try
        {
            Task ready = Task.CompletedTask;
            await _owner.InvokeAsync(() => ready = AwaitRender()).ConfigureAwait(false);
            await ready.ConfigureAwait(false);
            try
            {
                if (_navigation is { } navigation) await navigation.DisposeAsync().ConfigureAwait(false);
            }
            finally { await _owner.InvokeAsync(Detach).ConfigureAwait(false); }
        }
        finally { await Context.Scope.DisposeAsync().ConfigureAwait(false); }
    }

    private Task AwaitRender() =>
        _rendering ? (_renderEnded ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task : Task.CompletedTask;

    private void EndRender()
    {
        _rendering = false;
        var ended = _renderEnded;
        _renderEnded = null;
        ended?.TrySetResult();
    }

    private void Detach()
    {
        _closed = true;
        _navigation = null;
        Root.SizeChanged -= OnSizeChanged;
        Context.Window.Destroying -= OnDestroying;
        if (_animations is { } animations)
        {
            Context.Window.Activated -= OnWindowActivated;
            Context.Window.Deactivated -= OnWindowDeactivated;
            Context.Window.Resumed -= OnWindowResumed;
            Context.Window.Stopped -= OnWindowStopped;
            animations.Visibility.RenderAvailabilityChanged -= OnNotificationVisibility;
            if (_notifications is { } host) animations.MotionPreferenceChanged -= host.SetReducedMotion;
        }
        if (_overlays is { } overlays)
        {
            overlays.Dispose();
            Root.Children.Remove(overlays.OverlayLayer);
            Root.Children.Remove(overlays.ModalLayer);
            _overlays = null;
        }
        if (_notificationSurface is { } surface)
        {
            _notifications?.Dispose();
            Root.Children.Remove(surface);
            _notifications = null;
            _notificationSurface = null;
        }
        _notificationFrames?.Dispose();
        _notificationFrames = null;
        _animations?.Dispose();
        _animations = null;
        _theme?.Dispose();
        _theme = null;
        _layout.Clear();
        if (ReferenceEquals(_page.Content, Root)) _page.Content = null;
        CurrentLayout = null;
        LayoutChanged = null;
        if (_pageOptions?.Title is not null) TrySetTitle(_titleBeforeOverride);
        _pageOptions = null;
    }

    private static UiError Error(string code, Exception failure) =>
        new(code, string.IsNullOrWhiteSpace(failure.Message) ? "The workspace operation failed." : failure.Message);

    private sealed class DispatcherFrames : IDisposable
    {
        private readonly IDispatcherTimer _timer;
        private readonly Action<double> _draw;

        internal DispatcherFrames(IDispatcher dispatcher, Action<double> draw)
        {
            _draw = draw;
            _timer = dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(16);
            _timer.IsRepeating = true;
            _timer.Tick += Tick;
            _timer.Start();
        }

        private void Tick(object? sender, EventArgs args) => _draw(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= Tick;
        }
    }
}

/// <summary>Registers a workspace definition for use in MauiProgram.</summary>
public static class UiWorkspaceRegistration
{
    /// <summary>Registers immutable navigation defaults; each workspace creates its own service.</summary>
    public static MauiAppBuilder ConfigureNavigation(this MauiAppBuilder builder, Action<UiNavigationConfigurationBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        var navigation = new UiNavigationConfigurationBuilder();
        configure(navigation);
        builder.Services.AddSingleton(navigation.Build());
        return builder;
    }

    /// <summary>Validates an app's workspace profiles and registers the shared factory.</summary>
    public static MauiAppBuilder UseLaveyanaWorkspace(this MauiAppBuilder builder, Action<UiWorkspaceBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        var workspace = new UiWorkspaceBuilder();
        configure(workspace);
        builder.Services.AddLaveyanaUiCore()
            .AddSingleton(workspace.Build())
            .AddSingleton<UiWorkspaceFactory>();
        return builder;
    }
}
