using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class AnimationCoordinatorTests
{
    [Test]
    public void VisibleActivitiesShareTheSourceAndRespectBothFrameLimits()
    {
        var source = new TestFrames();
        using var animation = new UiAnimationCoordinator(new ImmediateDispatcher(), source.Start, new() { FrameRate = UiFrameRate.Fps60 });
        var all = new List<UiRenderFrame>();
        var slow = new List<UiRenderFrame>();
        using var spectrum = animation.TrackFrames(all.Add);
        using var page = animation.TrackFrames(slow.Add, 30, visible: false);
        Assert.That(source.Starts, Is.EqualTo(1));
        page.Resume();

        for (int i = 0; i <= 240; i++) source.Tick(i / 240d);
        Assert.That(all.Count, Is.EqualTo(61));
        Assert.That(slow.Count, Is.EqualTo(31));
        Assert.That(slow[^1].Timestamp, Is.EqualTo(1));
        page.Suspend();
        animation.Configure(new() { FrameRate = UiFrameRate.Fps30 });
        animation.SetReducedMotion(true);
        for (int i = 241; i <= 480; i++) source.Tick(i / 240d);
        Assert.That(all.Count, Is.EqualTo(91));
        Assert.That(slow.Count, Is.EqualTo(31));

        animation.Visibility.Update(screenInteractive: false);
        Assert.That(source.Active, Is.False);
        Assert.That(source.Stops, Is.EqualTo(1));
        source.Tick(3);
        Assert.That(all.Count, Is.EqualTo(91));
        animation.Visibility.Update(screenInteractive: true);
        source.Tick(5);
        Assert.That(source.Starts, Is.EqualTo(2));
        Assert.That(all[^1].Elapsed, Is.LessThan(.04));
    }

    [Test]
    public async Task SupersededAndCancelledTransitionsReleaseTheFrameSource()
    {
        var source = new TestFrames();
        using var animation = new UiAnimationCoordinator(new ImmediateDispatcher(), source.Start);
        var view = new BoxView();
        var first = animation.AnimateAsync(view, "slide", value => view.TranslationX = 100 * value,
            TimeSpan.FromSeconds(1), Easing.Linear);
        source.Tick(0);
        source.Tick(.4);
        Assert.That(view.TranslationX, Is.EqualTo(40).Within(.0001));

        double from = view.TranslationX;
        using var stop = new CancellationTokenSource();
        var replacement = animation.AnimateAsync(view, "slide", value => view.TranslationX = from * (1 - value),
            TimeSpan.FromSeconds(1), Easing.Linear, cancellationToken: stop.Token);
        Assert.That(first.IsCanceled, Is.True);
        source.Tick(.5);
        source.Tick(1);
        Assert.That(view.TranslationX, Is.EqualTo(20).Within(.0001));
        await stop.CancelAsync();
        Assert.That(replacement.IsCanceled, Is.True);
        Assert.That(view.TranslationX, Is.EqualTo(20).Within(.0001));
        Assert.That(source.Active, Is.False);
    }

    [Test]
    public void WindowLimitKeepsLaterSubscribersOnTheSameFrames()
    {
        var source = new TestFrames();
        using var animation = new UiAnimationCoordinator(new ImmediateDispatcher(), source.Start, new() { FrameRate = UiFrameRate.Fps60 });
        var first = new List<double>();
        var second = new List<double>();
        using var one = animation.TrackFrames(frame => first.Add(frame.Timestamp));
        source.Tick(0);
        using var two = animation.TrackFrames(frame => second.Add(frame.Timestamp), 120);
        source.Tick(1d / 120);
        Assert.That(second, Is.Empty);
        source.Tick(2d / 120);
        source.Tick(3d / 120);
        source.Tick(4d / 120);
        Assert.That(second, Is.EqualTo(first.Skip(1)));
        Assert.That(second.Count, Is.EqualTo(2));
    }

    [Test]
    public async Task VisibilityAndReducedMotionSettleTransitionsExactlyOnce()
    {
        var source = new TestFrames();
        using var animation = new UiAnimationCoordinator(new ImmediateDispatcher(), source.Start);
        var view = new Label();
        var samples = new List<double>();
        var first = animation.AnimateAsync(view, "fade", samples.Add);
        animation.Visibility.Update(active: false);
        await first;
        Assert.That(samples, Is.EqualTo(new[] { 0d, 1d }));
        Assert.That(source.Active, Is.False);

        animation.Visibility.Update(active: true);
        var second = animation.AnimateAsync(view, "fade", samples.Add);
        view.IsVisible = false;
        await second;
        Assert.That(samples, Is.EqualTo(new[] { 0d, 1d, 0d, 1d }));
        view.IsVisible = true;
        var third = animation.AnimateAsync(view, "fade", samples.Add);
        animation.SetReducedMotion(true);
        await third;
        await animation.AnimateAsync(view, "fade", samples.Add);
        Assert.That(samples, Is.EqualTo(new[] { 0d, 1d, 0d, 1d, 0d, 1d, 1d }));
        Assert.That(source.Active, Is.False);
    }

    [Test]
    public async Task RehidingASectionCancelsItsAppearanceAndClosingReleasesWindowFrames()
    {
        var dispatcher = new ImmediateDispatcher();
        var definition = new UiWorkspaceBuilder().View(UiWorkspaceSlots.Content, _ => new Grid())
            .View(UiWorkspaceSlots.Navigation, _ => new Label()).FiveZoneFallback("five").Build();
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var workspace = new UiWorkspaceFactory(definition).Attach(new Window(new ContentPage()), application, dispatcher);
        var source = new TestFrames();
        workspace.UseAnimations(source.Start);
        var viewport = new UiWorkspaceViewport(1300, 700, DevicePlatform.WinUI, DeviceIdiom.Desktop);
        Assert.That(workspace.Resize(viewport).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var frame = (Grid)workspace.FindView(UiWorkspaceSlots.Navigation)!.Parent!;
        var hide = new UiWorkspacePageOptions().SetVisibility(UiWorkspaceSlots.Navigation, UiWorkspaceVisibility.Reserve);
        Assert.That(workspace.SetPage(hide).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(frame.Opacity, Is.Zero);
        Assert.That(workspace.SetPage(null).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(frame.Opacity, Is.InRange(.81, .99));
        Assert.That(source.Active, Is.True);
        Assert.That(workspace.SetPage(hide).Status, Is.EqualTo(UiResultStatus.Succeeded));
        source.Tick(1);
        Assert.That(frame.Opacity, Is.Zero);
        Assert.That(source.Active, Is.False);

        var overlays = workspace.UseOverlays(new(dispatcher));
        var open = overlays.Show(new Label());
        Assert.That(source.Active, Is.True);
        await workspace.DisposeAsync();
        Assert.That(open.Completion.IsCompletedSuccessfully, Is.True);
        Assert.That(source.Active, Is.False);
    }

    [Test]
    public void FaultedActivityDoesNotInterruptHealthyFramesAndCanExplicitlyResume()
    {
        var source = new TestFrames();
        using var animation = new UiAnimationCoordinator(new ImmediateDispatcher(), source.Start);
        int failed = 0, healthy = 0;
        bool fail = true;
        using var bad = animation.TrackFrames(_ =>
        {
            failed++;
            if (fail) throw new InvalidOperationException("spectrum failed");
        });
        using var good = animation.TrackFrames(_ => healthy++);
        source.Tick(1);
        source.Tick(2);
        Assert.That(failed, Is.EqualTo(1));
        Assert.That(healthy, Is.EqualTo(2));
        Assert.That(animation.FailedFrameCallbacks, Is.EqualTo(1));
        Assert.That(animation.LastFrameError?.Code, Is.EqualTo("render.callback"));
        Assert.That(source.Active, Is.True);

        fail = false;
        bad.Resume();
        source.Tick(3);
        Assert.That(failed, Is.EqualTo(2));
        Assert.That(healthy, Is.EqualTo(3));
        animation.Visibility.Update(active: false);
        Assert.That(source.Active, Is.False);
        animation.Visibility.Update(active: true);
        source.Tick(4);
        Assert.That(failed, Is.EqualTo(3));
        Assert.That(healthy, Is.EqualTo(4));
    }

    [Test]
    public async Task FailedFiniteMotionFaultsItsTaskWithoutInterruptingOtherActivities()
    {
        var source = new TestFrames();
        using var animation = new UiAnimationCoordinator(new ImmediateDispatcher(), source.Start);
        var view = new Label();
        var motion = animation.AnimateAsync(view, "faulting", progress =>
        {
            if (progress > 0) throw new InvalidOperationException("motion failed");
        }, TimeSpan.FromSeconds(1), Easing.Linear);
        int healthy = 0;
        using var frames = animation.TrackFrames(_ => healthy++);
        source.Tick(1);
        source.Tick(1.5);
        Assert.That(motion.IsFaulted, Is.True);
        Assert.That((await ObserveFailure(motion)).Message, Is.EqualTo("motion failed"));
        source.Tick(2);
        Assert.That(healthy, Is.EqualTo(3));
        Assert.That(animation.FailedFrameCallbacks, Is.Zero);
        frames.Dispose();
        Assert.That(source.Active, Is.False);

        static async Task<Exception> ObserveFailure(Task task)
        {
            try { await task; }
            catch (Exception failure) { return failure; }
            throw new AssertionException("Expected a failed motion.");
        }
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }

    private sealed class TestFrames
    {
        private Action<double>? _tick;
        internal int Starts { get; private set; }
        internal int Stops { get; private set; }
        internal bool Active => _tick is not null;
        internal IDisposable Start(Action<double> tick)
        {
            Assert.That(_tick, Is.Null);
            _tick = tick;
            Starts++;
            return new Stop(this);
        }

        internal void Tick(double timestamp) => _tick?.Invoke(timestamp);

        private sealed class Stop(TestFrames source) : IDisposable
        {
            public void Dispose()
            {
                source._tick = null;
                source.Stops++;
            }
        }
    }
}
