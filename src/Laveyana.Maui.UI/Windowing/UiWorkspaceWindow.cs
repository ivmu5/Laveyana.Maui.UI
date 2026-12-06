using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Dispatching;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Notifications;
using Laveyana.Maui.UI.Overlays;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Devices;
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
    private UiWorkspacePageOptions? _pageOptions;
    private UiWorkspaceViewport? _viewport;
    private UiOverlayHost? _overlays;
    private UiNotificationHost? _notifications;
    private Grid? _notificationSurface;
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

    /// <summary>Enables the shared overlay stack for this window and its input router.</summary>
    public UiOverlayHost UseOverlays(UiInputRouter input)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(input);
        if (_overlays is { } existing)
        {
            if (!ReferenceEquals(existing.Router, input))
                throw new InvalidOperationException("The workspace already uses a different input router.");
            return existing;
        }
        var host = new UiOverlayHost(Root, _owner, input, _layout.SetHostedModal, _layout.IsInModalLayer);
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
        var host = onFrameDemandChanged is null ? new UiNotificationHost(surface, style, topInset)
            : new UiNotificationHost(surface, style, topInset, onFrameDemandChanged);
        host.SetCompactRailInset(CurrentLayout?.Plan.CompactRailInset ?? 12);
        _layout.AttachSurface(surface, UiWorkspaceLayer.Overlay, 1);
        _notificationSurface = surface;
        return _notifications = host;
    }

    /// <summary>Gets an already created slot view, including a detached one.</summary>
    public TView? FindView<TView>(UiWorkspaceSlot<TView> slot) where TView : View
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(slot);
        return _layout.Find(slot);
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
        VerifyAccess();
        if (_rendering) return UiResult<UiWorkspaceLayoutPlan?>.Failure(new UiError("workspace.busy", "The workspace is applying a layout."));
        var copy = options?.Copy();
        if (_viewport is { } viewport)
        {
            var rendered = Render(viewport, copy);
            return rendered.TryGetValue(out var plan) ? UiResult<UiWorkspaceLayoutPlan?>.Success(plan)
                : UiResult<UiWorkspaceLayoutPlan?>.Failure(rendered.Error!);
        }

        _rendering = true;
        string? title = Context.Window.Title;
        try
        {
            _definition.Resolve(new UiWorkspaceViewport(1, 1, default, default), copy);
            ChangeTitle(copy, title);
            _pageOptions = copy;
            return UiResult<UiWorkspaceLayoutPlan?>.Success(null);
        }
        catch (Exception failure)
        {
            return UiResult<UiWorkspaceLayoutPlan?>.Failure(Error("workspace.page", RollbackTitle(title, failure)));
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
        _overlays?.SuspendPlacement(true);
        string? title = Context.Window.Title;
        try
        {
            var plan = _definition.Resolve(viewport, options);
            _layout.Apply(plan.Plan, slot => _definition.CreateView(slot, Context), () => ChangeTitle(options, title));
            CurrentLayout = plan;
            _viewport = viewport;
            _pageOptions = options;
            _notifications?.SetCompactRailInset(plan.Plan.CompactRailInset);
            return UiResult<UiWorkspaceLayoutPlan>.Success(plan);
        }
        catch (Exception failure)
        {
            return UiResult<UiWorkspaceLayoutPlan>.Failure(Error("workspace.layout", RollbackTitle(title, failure)));
        }
        finally
        {
            EndRender();
            _overlays?.SuspendPlacement(false);
        }
    }

    private void ChangeTitle(UiWorkspacePageOptions? page, string? currentTitle)
    {
        if (page?.Title is null && _pageOptions?.Title is null) return;
        string? previous = _pageOptions?.Title is null ? currentTitle : _titleBeforeOverride;
        RestoreTitle(page?.Title ?? previous);
        _titleBeforeOverride = previous;
    }

    private void RestoreTitle(string? title)
    {
        if (Context.Window.Title != title) Context.Window.Title = title;
    }

    private Exception RollbackTitle(string? title, Exception failure)
    {
        try { RestoreTitle(title); }
        catch (Exception rollback) { return new AggregateException("Applying and restoring the window title both failed.", failure, rollback); }
        return failure;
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
            LastError = Resize(new(Root.Width, Root.Height, device.Platform, device.Idiom)).Error;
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
            await _owner.InvokeAsync(Detach).ConfigureAwait(false);
        }
        finally { await Context.Scope.DisposeAsync().ConfigureAwait(false); }
    }

    private Task AwaitRender() =>
        _rendering ? (_renderEnded ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task : Task.CompletedTask;

    private void EndRender()
    {
        _rendering = false;
        _renderEnded?.TrySetResult();
    }

    private void Detach()
    {
        _closed = true;
        Root.SizeChanged -= OnSizeChanged;
        Context.Window.Destroying -= OnDestroying;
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
        _layout.Clear();
        if (ReferenceEquals(_page.Content, Root)) _page.Content = null;
        CurrentLayout = null;
        if (_pageOptions?.Title is not null) RestoreTitle(_titleBeforeOverride);
    }

    private static UiError Error(string code, Exception failure) =>
        new(code, string.IsNullOrWhiteSpace(failure.Message) ? "The workspace operation failed." : failure.Message);
}

/// <summary>Registers a workspace definition for use in MauiProgram.</summary>
public static class UiWorkspaceRegistration
{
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
