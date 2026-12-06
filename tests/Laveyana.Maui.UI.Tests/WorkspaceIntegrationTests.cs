using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Overlays;
using Laveyana.Maui.UI.Resources;
using Laveyana.Maui.UI.Scheduling;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.Themes;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class WorkspaceIntegrationTests
{
    [Test, Repeat(5)]
    public async Task SharedJobResultsResumeInHiddenWindowsAndEachWindowKeepsItsOwnHistory()
    {
        var groupKey = new UiKey<UiResourceGroup>("integration.resources");
        var dispatcher = new ImmediateDispatcher();
        // This deterministic test dispatcher represents one logical, serialized UI context.
        var state = new UiStateOwner(dispatcher).Create(() => new IntegrationState());
        IObservableState observable = state;
        var home = new UiPageKey<int>("integration.home");
        var choose = new UiPageKey<int>("integration.choose");
        await using var services = new ServiceCollection().AddLaveyanaDiagnosticBuffer()
            .AddLaveyanaResources(new(new(1, 1, 1))).AddLaveyanaJobs().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var scheduler = application.Services.GetRequiredService<UiJobScheduler>();
        await using var jobs = scheduler.CreateGroup(groupKey);
        var one = OpenWindow();
        var two = OpenWindow();
        await using var ownerOne = one.Workspace;
        await using var ownerTwo = two.Workspace;
        await using var navOne = one.Navigation;
        await using var navTwo = two.Navigation;
        Assert.That((await navOne.StartAsync()).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await navTwo.StartAsync()).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(one.Presenter.ActivePage!.VisualActivityCount, Is.EqualTo(1));

        one.Coordinator.Visibility.Update(visible: false);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = jobs.Submit<int>(new(new(groupKey, MinimumCpu: 1, PreferredCpu: 1, MaximumCpu: 1)), async context =>
        {
            started.TrySetResult();
            await finish.Task.WaitAsync(context.Stopping);
            return 7;
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(scheduler.GetUsage().Running, Is.EqualTo(1));
        finish.TrySetResult();
        var outcome = await job.WaitAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        state.Value = outcome.Value;
        Assert.That(one.Label.Text, Is.EqualTo("0"));
        Assert.That(two.Label.Text, Is.EqualTo("7"));
        one.Coordinator.Visibility.Update(visible: true);
        Assert.That(one.Label.Text, Is.EqualTo("7"));
        Assert.That(scheduler.GetUsage().Running, Is.Zero);

        var modal = one.Workspace.UseOverlays(one.Input).Show(new Label(), new() { IsModal = true });
        Assert.That((await one.Input.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(await modal.Completion, Is.EqualTo(UiOverlayCloseReason.Back));
        var result = (await navOne.OpenForResultAsync<int, int>(choose, 0)).Value;
        Assert.That(navTwo.Snapshot.Current!.Page, Is.EqualTo(home.At(0)));
        Assert.That((await result.CompleteAsync(9)).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await result.Completion).Value, Is.EqualTo(9));
        Assert.That(navOne.Snapshot.Current!.Page, Is.EqualTo(home.At(0)));
        Assert.That(navTwo.Snapshot.Revision, Is.EqualTo(1));
        await navOne.DisposeAsync();
        await ownerOne.DisposeAsync();
        state.Value = 11;
        Assert.That(two.Label.Text, Is.EqualTo("11"));
        Assert.That(ownerTwo.Context.Scope.Stopping.IsCancellationRequested, Is.False);

        (UiWorkspaceWindow Workspace, UiNavigationScope Navigation, UiPageLifecyclePresenter Presenter,
            UiAnimationCoordinator Coordinator, UiInputRouter Input, Label Label) OpenWindow()
        {
            var outlet = new ContentView();
            var label = new Label { Text = state.Value.ToString() };
            var factory = new UiWorkspaceFactory(new UiWorkspaceBuilder().View(UiWorkspaceSlots.Content, _ => outlet)
                .FiveZoneFallback("integration").Build());
            var window = factory.Attach(new Window(new ContentPage()), application, dispatcher);
            Assert.That(window.Resize(new(900, 600, DevicePlatform.WinUI, DeviceIdiom.Desktop)).Status, Is.EqualTo(UiResultStatus.Succeeded));
            window.UseTheme(new() { Mode = UiThemeMode.Light });
            var frames = window.UseAnimations(_ => new FrameLifetime());
            var presenter = new UiPageLifecyclePresenter(window, outlet, dispatcher, address => ReferenceEquals(address.Key, choose)
                ? new(_ => new(new Label { Text = "Choice" }))
                : new(page =>
                {
                    page.TrackVisual(observable.Subscribe(change => label.Text = change.Snapshot.Get(IntegrationState.ObservableKeys.Value).ToString()));
                    return new(label);
                }), visibility: frames.Visibility);
            var navigation = new UiNavigationScope(presenter, new() { StartPage = home.At(0) }, window.Context.Scope.Stopping);
            return (window, navigation, presenter, frames, new(dispatcher), label);
        }
    }

    private sealed class FrameLifetime : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }
}

[ObservableObject]
internal sealed partial class IntegrationState
{
    [Observable] public partial int Value { get; set; }
}
