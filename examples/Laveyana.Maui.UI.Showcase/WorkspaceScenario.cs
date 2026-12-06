using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Android.Display;
using Laveyana.Maui.UI.Android.Input;
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Dispatching;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Notifications;
using Laveyana.Maui.UI.Overlays;
using Laveyana.Maui.UI.Resources;
using Laveyana.Maui.UI.Scheduling;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.Themes;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

namespace Laveyana.Maui.UI.Showcase;

internal sealed class WorkspaceScenario
{
    private static readonly UiPageKey<int> Home = new("showcase.home");
    private static readonly UiPageKey<int> Choice = new("showcase.choice");
    private static readonly UiKey<UiResourceGroup> Work = new("showcase.work");
    private readonly ShowcaseState _state;
    private readonly Action _openAnother;
    private readonly UiResourceCoordinator _resources;
    private readonly UiJobScheduler _scheduler;
    private readonly UiJobGroup _jobs;
    private readonly UiDiagnosticBuffer _buffer;
    private readonly UiDiagnostics _diagnostics;
    private readonly UiWorkspaceWindow _workspace;
    private readonly UiAnimationCoordinator _animation;
    private readonly UiNotificationHost _notifications;
    private readonly UiJobNotificationAdapter _jobCards;
    private readonly UiOverlayHost _overlays;
    private readonly UiNavigationScope _navigation;
    private readonly UiPageLifecyclePresenter _pages;
    private readonly IDisposable _back, _home;
    private UiAndroidInputAdapter? _nativeInput;
    private Task? _closing;

    internal WorkspaceScenario(UiScope application, ShowcaseState state, Action openAnother)
    {
        _state = state;
        _openAnother = openAnother;
        var services = application.Services;
        _resources = services.GetRequiredService<UiResourceCoordinator>();
        _scheduler = services.GetRequiredService<UiJobScheduler>();
        _buffer = services.GetRequiredService<UiDiagnosticBuffer>();
        _diagnostics = services.GetRequiredService<UiDiagnostics>();
        _jobs = _scheduler.CreateGroup(Work);

        Window = new(new ContentPage()) { Title = "Workspace showcase" };
        var dispatcher = new MauiUiDispatcher(Window.Dispatcher);
        var input = new UiInputRouter(dispatcher);
        var content = new ContentView();
        var definition = new UiWorkspaceBuilder()
            .View(UiWorkspaceSlots.Header, _ => new UiNavigationBar(input))
            .View(UiWorkspaceSlots.Content, _ => content)
            .View(UiWorkspaceSlots.Navigation, _ => ActionButton("Home", GoHomeAsync))
            .View(UiWorkspaceSlots.Actions, _ => ActionButton("Export diagnostics", ExportAsync))
            .FiveZoneFallback("showcase")
            .Build();
        _workspace = new UiWorkspaceFactory(definition).Attach(Window, application, dispatcher);
        _workspace.UseTheme(new() { Mode = UiThemeMode.System });
        _animation = _workspace.UseAnimations(draw => UiAndroidFrameLoop.Start(draw) ?? throw new InvalidOperationException("No display source."));
        _animation.SetReducedMotion(!UiAndroidFrameLoop.SystemAnimationsEnabled);
        _notifications = _workspace.UseNotifications();
        _jobCards = _notifications.ObserveJobs(new() { MaximumActive = 16 });
        _overlays = _workspace.UseOverlays(input);
        _pages = new UiPageLifecyclePresenter(_workspace, content, dispatcher,
            address => ReferenceEquals(address.Key, Choice) ? new(CreateChoice) : new(CreateHome), visibility: _animation.Visibility);
        _navigation = new UiNavigationScope(_pages, new() { StartPage = Home.At(0), HomePage = Home.At(0) },
            _workspace.Context.Scope.Stopping);
        _back = input.RegisterNavigation(UiInputLayer.PageScope, _navigation);
        _home = input.RegisterHome(_navigation);
        Window.Created += (_, _) =>
        {
            if (Window.Handler?.PlatformView is AndroidX.Activity.ComponentActivity activity)
                _nativeInput = new(activity, input);
            _ = RunAsync(async () => { await _navigation.StartAsync(); });
        };
        Window.Activated += (_, _) => _animation.SetReducedMotion(!UiAndroidFrameLoop.SystemAnimationsEnabled);
        Window.Destroying += (_, _) => _ = CloseAsync();
    }

    internal Window Window { get; }

    private UiNavigationView CreateHome(UiPageContext page)
    {
        var result = Ui.Text("Shared jobs");
        result.BindingContext = _state;
        result.SetBinding(Label.TextProperty, static (ShowcaseState state) => state.Summary);
        var frames = Ui.Text("Frames");
        int samples = 0;
        page.TrackVisual(_animation.TrackFrames(frame =>
        {
            if (++samples % 6 == 0) frames.Text = $"Frames delivered: {_animation.GetFrameUsage().WindowFrames}";
        }, framesPerSecond: 15, visible: false));
        var diagnostics = Ui.Switch(_buffer.Enabled);
        diagnostics.Toggled += (_, args) => _buffer.Enabled = args.Value;
        var options = Ui.Button("Actions");
        options.Clicked += (_, _) => _overlays.ShowMenu(options,
            [new("Another window", () => _ = RunAsync(() => { _openAnother(); return Task.CompletedTask; })),
             new("Export diagnostics", () => _ = RunAsync(ExportAsync))]);
        var body = Ui.Stack(8, result, frames, ActionButton("Run sample job", StartJobAsync),
            ActionButton("Choose a value", ChooseAsync), Ui.SettingRow("Collect diagnostics", diagnostics), options);
        body.Padding = 12;
        return new(new ScrollView { Content = body });
    }

    private UiNavigationView CreateChoice(UiPageContext page)
    {
        var result = page.Entry.GetResult<int>() ?? throw new InvalidOperationException("The choice page needs a result session.");
        var body = Ui.Stack(8, Ui.Text("Choose a value"),
            ActionButton("One", async () => { await result.CompleteAsync(1); }),
            ActionButton("Two", async () => { await result.CompleteAsync(2); }),
            ActionButton("Cancel", async () => { await result.CancelAsync(); }));
        body.Padding = 12;
        return new(body);
    }

    private async Task ChooseAsync()
    {
        var opened = await _navigation.OpenForResultAsync<int, int>(Choice, 0);
        if (!opened.TryGetValue(out var session)) return;
        var result = await session.Completion;
        if (result.TryGetValue(out int choice)) _state.LastChoice = choice;
    }

    private async Task GoHomeAsync() => await _navigation.HomeAsync();

    private async Task StartJobAsync()
    {
        var options = new UiJobOptions(new(Work, MinimumCpu: 1, PreferredCpu: 1, MaximumCpu: 1));
        var running = _jobs.Submit<int>(options, static async job =>
        {
            for (int step = 1; step <= 20; step++)
            {
                await job.CheckpointAsync();
                await job.AwaitWithoutResourcesAsync(static async token => { await Task.Delay(60, token); return 0; });
                job.ReportProgress(step / 20d);
            }
            return 1;
        });
        _jobCards.TryTrack(running, "Sample job");
        var result = await running.WaitAsync(_workspace.Context.Scope.Stopping);
        if (result.TryGetValue(out int count)) _state.CompletedJobs += count;
    }

    private async Task ExportAsync()
    {
        if (_buffer.Enabled)
        {
            var resources = _resources.GetUsage();
            var jobs = _scheduler.GetUsage();
            var frames = _animation.GetFrameUsage();
            _diagnostics.TryWriteMetric("resources", "pending", resources.Pending);
            _diagnostics.TryWriteMetric("jobs", "waiting", jobs.Waiting);
            _diagnostics.TryWriteMetric("jobs", "running", jobs.Running);
            _diagnostics.TryWriteMetric("pages", "retained", _pages.RetainedPageCount);
            _diagnostics.TryWriteMetric("pages", "visual-activities", _pages.ActivePage?.VisualActivityCount ?? 0);
            _diagnostics.TryWriteMetric("navigation", "revision", _navigation.Snapshot.Revision);
            _diagnostics.TryWriteMetric("frames", "source-ticks", frames.SourceTicks);
            _diagnostics.TryWriteMetric("frames", "window-frames", frames.WindowFrames);
            _diagnostics.TryWriteMetric("frames", "callbacks", frames.SubscriberCallbacks);
        }
        string file = Path.Combine(FileSystem.CacheDirectory, $"laveyana-showcase-diagnostics-{Guid.NewGuid():N}.json");
        await using var stream = File.Create(file);
        await _buffer.ExportAsync(stream, _workspace.Context.Scope.Stopping);
        _notifications.ShowNotification("Diagnostics saved", file);
    }

    private Button ActionButton(string caption, Func<Task> action)
    {
        var button = Ui.Button(caption);
        button.Clicked += (_, _) => _ = RunAsync(action);
        return button;
    }

    private async Task RunAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception failure)
        {
            _diagnostics.TryWrite("showcase", "action.failed", System.Diagnostics.Tracing.EventLevel.Warning);
            if (!_workspace.Context.Scope.Stopping.IsCancellationRequested)
                _notifications.ShowNotification("Action failed", failure.Message);
        }
    }

    internal Task CloseAsync() => _closing ??= CloseCoreAsync();

    private async Task CloseCoreAsync()
    {
        _nativeInput?.Dispose();
        _nativeInput = null;
        _back.Dispose();
        _home.Dispose();
        try
        {
            try { await _jobs.DisposeAsync(); }
            finally { await _workspace.DisposeAsync(); }
        }
        catch (Exception) { _diagnostics.TryWrite("showcase", "shutdown.failed", System.Diagnostics.Tracing.EventLevel.Warning); }
    }
}

[ObservableObject]
internal sealed partial class ShowcaseState
{
    [Observable] public partial int CompletedJobs { get; set; }
    [Observable] public partial int LastChoice { get; set; }
    [Computed(nameof(FormatSummary), nameof(CompletedJobs), nameof(LastChoice))]
    public partial string Summary { get; }

    private string FormatSummary() => $"Completed jobs: {CompletedJobs}. Last choice: {LastChoice}.";
}
