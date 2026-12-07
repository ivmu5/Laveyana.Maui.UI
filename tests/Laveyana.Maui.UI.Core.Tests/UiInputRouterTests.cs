using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Navigation;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class UiInputRouterTests
{
    private static readonly UiPageKey<int> Page = new("page");
    private static readonly UiInputOutcome Handled = new(UiInputStatus.Handled);

    [Test]
    public async Task BackRunsTheLayersInOrderWithTheNewestOverlayFirst()
    {
        var router = new UiInputRouter(new ImmediateDispatcher());
        var visited = new List<string>();
        using var fallback = router.Register(UiInputLayer.Platform, (_, _) =>
        {
            visited.Add("platform");
            return ValueTask.FromResult(Handled);
        });
        using var home = Record(UiInputLayer.Home, "home");
        using var oldOverlay = Record(UiInputLayer.Overlay, "old overlay");
        using var writer = Record(UiInputLayer.Focus, "focus");
        using var modal = Record(UiInputLayer.Modal, "modal");
        using var currentOverlay = Record(UiInputLayer.Overlay, "current overlay");
        using var page = Record(UiInputLayer.PageScope, "page");
        using var nested = Record(UiInputLayer.NestedScope, "nested");
        using var workspace = Record(UiInputLayer.Workspace, "workspace");

        var result = await router.RouteAsync(new(UiInputAction.Back, UiInputSource.SystemBack));
        Assert.That(result.Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(visited, Is.EqualTo(new[] { "modal", "current overlay", "old overlay", "focus", "nested", "page", "workspace", "home", "platform" }));

        IDisposable Record(UiInputLayer layer, string description) => router.Register(layer, (_, _) =>
        {
            visited.Add(description);
            return ValueTask.FromResult(default(UiInputOutcome));
        });
    }

    [TestCase(UiInputStatus.Handled)]
    [TestCase(UiInputStatus.Cancelled)]
    [TestCase(UiInputStatus.Failed)]
    public async Task OnlyNotHandledCanReachTheParent(UiInputStatus status)
    {
        var router = new UiInputRouter(new ImmediateDispatcher());
        using var modal = router.Register(UiInputLayer.Modal, (_, _) => ValueTask.FromResult(new UiInputOutcome(status)));
        int parentCalls = 0;
        using var parent = router.Register(UiInputLayer.PageScope, (_, _) =>
        {
            parentCalls++;
            throw new InvalidOperationException("Parent should remain open.");
        });
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(status));
        Assert.That(parentCalls, Is.Zero);
        modal.Dispose();
        var failed = await router.RouteAsync(new(UiInputAction.Back));
        Assert.That(failed.Status, Is.EqualTo(UiInputStatus.Failed));
        Assert.That(failed.Error?.Message, Is.EqualTo("Parent should remain open."));
    }

    [Test]
    public async Task AnInFlightHandlerCannotFallThroughAfterCancellationOrVisitADisposedTarget()
    {
        var router = new UiInputRouter(new ImmediateDispatcher());
        var pause = new TaskCompletionSource<UiInputOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var overlay = router.Register(UiInputLayer.Overlay, (_, _) => new(pause.Task));
        using var focus = router.Register(UiInputLayer.Focus, (_, _) => throw new AssertionException("Disposed target was reached."));
        using var fallback = router.Register(UiInputLayer.Platform, (_, _) => ValueTask.FromResult(Handled));
        var active = router.RouteAsync(new(UiInputAction.Back));
        focus.Dispose();
        pause.SetResult(default);
        Assert.That((await active).Status, Is.EqualTo(UiInputStatus.Handled));

        using var cancellation = new CancellationTokenSource();
        var paused = new TaskCompletionSource<UiInputOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var modal = router.Register(UiInputLayer.Modal, (_, _) => new(paused.Task));
        var cancelled = router.RouteAsync(new(UiInputAction.Back), cancellation.Token);
        cancellation.Cancel();
        paused.SetResult(default);
        Assert.That((await cancelled).Status, Is.EqualTo(UiInputStatus.Cancelled));
    }

    [Test]
    public async Task RegistrationChangesOnlyAffectLaterRoutesAndPreserveTheLayerLimit()
    {
        var router = new UiInputRouter(new ImmediateDispatcher());
        var pause = new TaskCompletionSource<UiInputOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var overlay = router.Register(UiInputLayer.Overlay, (_, _) => new(pause.Task));
        using var fallback = router.Register(UiInputLayer.Platform, (_, _) => ValueTask.FromResult(Handled));
        var request = new UiInputRequest(UiInputAction.Back);
        var active = router.RouteCoreAsync(request, default, UiInputLayer.Focus);

        using var modal = router.Register(UiInputLayer.Modal, (_, _) => ValueTask.FromResult(Handled));
        pause.SetResult(default);

        Assert.That((await active).Status, Is.EqualTo(UiInputStatus.NotHandled));
        Assert.That((await router.RouteCoreAsync(request, default, UiInputLayer.Focus)).Status, Is.EqualTo(UiInputStatus.Handled));
        modal.Dispose();
        Assert.That((await router.RouteCoreAsync(request, default, UiInputLayer.Focus)).Status, Is.EqualTo(UiInputStatus.NotHandled));
        Assert.That((await router.RouteAsync(request)).Status, Is.EqualTo(UiInputStatus.Handled));
    }

    [Test]
    public async Task NestedScopeAndHomeHonorUnsavedDataGuards()
    {
        var parentPresenter = new Presenter();
        var childPresenter = new Presenter { AllowLeaving = false };
        await using var parent = new UiNavigationScope(parentPresenter, new() { HomePage = Page.At(0), Mode = UiNavigationMode.History });
        var child = parent.CreateChild(childPresenter, new() { Mode = UiNavigationMode.History });
        await parent.NavigateAsync(Page.At(1));
        await child.NavigateAsync(Page.At(7));
        var router = new UiInputRouter(new ImmediateDispatcher());
        bool selected = true;
        using var routeChild = router.RegisterNavigation(UiInputLayer.NestedScope, child, () => selected);
        using var routeParent = router.RegisterNavigation(UiInputLayer.PageScope, parent);
        using var home = router.RegisterHome(parent);
        int platform = 0;
        using var fallback = router.Register(UiInputLayer.Platform, (_, _) =>
        {
            platform++;
            return ValueTask.FromResult(Handled);
        });

        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Cancelled));
        Assert.That((await router.RouteAsync(new(UiInputAction.Home))).Status, Is.EqualTo(UiInputStatus.Cancelled));
        Assert.That(childPresenter.Confirmations, Is.EqualTo(new[] { UiNavigationAction.Back, UiNavigationAction.Home }));
        Assert.That(parent.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
        Assert.That(platform, Is.Zero);
        selected = false;
        parentPresenter.AllowLeaving = false;
        Assert.That((await router.RouteAsync(new(UiInputAction.Home))).Status, Is.EqualTo(UiInputStatus.Cancelled));
        Assert.That(parent.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
        parentPresenter.AllowLeaving = true;
        bool workspaceHandles = true;
        using var workspace = router.Register(UiInputLayer.Workspace, (_, _) =>
            ValueTask.FromResult(workspaceHandles ? Handled : default));
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(parent.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
        workspaceHandles = false;
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(parent.Snapshot.Current!.Page.Get(Page), Is.Zero);
        Assert.That(platform, Is.Zero);
    }

    [Test]
    public async Task ActionsTraverseTheSelectedHistoryAndCancelOnlyTemporaryPages()
    {
        var router = new UiInputRouter(new ImmediateDispatcher());
        await using var main = new UiNavigationScope(new Presenter(), new() { Mode = UiNavigationMode.History });
        var child = main.CreateChild(new Presenter(), new() { Mode = UiNavigationMode.History });
        await main.NavigateAsync(Page.At(1));
        await main.NavigateAsync(Page.At(2));
        await child.NavigateAsync(Page.At(7));
        await child.NavigateAsync(Page.At(8));
        using var routeChild = router.RegisterNavigation(UiInputLayer.NestedScope, child);
        using var routeMain = router.RegisterNavigation(UiInputLayer.PageScope, main);

        Assert.That((await router.RouteAsync(new(UiInputAction.Cancel))).Status, Is.EqualTo(UiInputStatus.NotHandled));
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(child.Snapshot.Current!.Page.Get(Page), Is.EqualTo(7));
        Assert.That(main.Snapshot.Current!.Page.Get(Page), Is.EqualTo(2));
        Assert.That((await router.RouteAsync(new(UiInputAction.Forward))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(child.Snapshot.Current!.Page.Get(Page), Is.EqualTo(8));
        long revision = child.Snapshot.Revision;
        Assert.That((await router.RouteAsync(new(UiInputAction.Refresh))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(child.Snapshot.Revision, Is.EqualTo(revision + 1));

        var result = (await child.OpenForResultAsync<int, string>(Page, 9)).Value;
        Assert.That((await router.RouteAsync(new(UiInputAction.Cancel))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(child.Snapshot.Current!.Page.Get(Page), Is.EqualTo(8));
        Assert.That((await result.Completion).Status, Is.EqualTo(UiResultStatus.Cancelled));
    }

    [Test]
    public void ShortAndLongGesturesDispatchOnceDespiteRepeatsAndDuplicateDownEvents()
    {
        var clock = new FakeTimeProvider();
        var router = new UiInputRouter(new ImmediateDispatcher());
        var requests = new List<UiInputRequest>();
        using var tracker = new UiInputPressTracker(router, clock, submit: input =>
        {
            requests.Add(input);
            return ValueTask.CompletedTask;
        });
        Assert.That(tracker.Press(UiInputGesture.MouseBack, UiInputSource.Mouse), Is.True);
        Assert.That(tracker.Press(UiInputGesture.MouseBack, UiInputSource.Mouse), Is.True);
        clock.Advance(TimeSpan.FromMilliseconds(599));
        Assert.That(requests, Is.Empty);
        Assert.That(tracker.Release(UiInputGesture.MouseBack), Is.True);
        Assert.That(tracker.Release(UiInputGesture.MouseBack), Is.False);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.That(requests, Is.EqualTo(new[] { new UiInputRequest(UiInputAction.Back, UiInputSource.Mouse) { Gesture = UiInputGesture.MouseBack } }));

        tracker.Press(UiInputGesture.AltLeft, UiInputSource.Keyboard);
        clock.Advance(TimeSpan.FromMilliseconds(600));
        Assert.That(requests.Last(), Is.EqualTo(new UiInputRequest(UiInputAction.Home, UiInputSource.Keyboard) { Gesture = UiInputGesture.AltLeft }));
        tracker.Press(UiInputGesture.AltLeft, UiInputSource.Keyboard, repeat: true);
        tracker.Release(UiInputGesture.AltLeft);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.That(requests.Count, Is.EqualTo(2));
    }

    [Test]
    public void FocusLossCancelsAHoldAndPredictiveBackCannotBecomeHome()
    {
        var clock = new FakeTimeProvider();
        var router = new UiInputRouter(new ImmediateDispatcher());
        var seen = new List<UiInputRequest>();
        using var tracker = new UiInputPressTracker(router, clock, submit: input => { seen.Add(input); return ValueTask.CompletedTask; });

        tracker.Press(UiInputGesture.AltLeft, UiInputSource.Keyboard);
        clock.Advance(TimeSpan.FromMilliseconds(500));
        tracker.CancelAll();
        tracker.Press(UiInputGesture.AltLeft, UiInputSource.Keyboard, repeat: true);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.That(tracker.Release(UiInputGesture.AltLeft), Is.False);
        Assert.That(seen, Is.Empty);

        tracker.Press(UiInputGesture.SystemBack, UiInputSource.PredictiveBack);
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.That(seen, Is.Empty);
        tracker.Release(UiInputGesture.SystemBack);
        Assert.That(seen, Is.EqualTo(new[] { new UiInputRequest(UiInputAction.Back, UiInputSource.PredictiveBack) { Gesture = UiInputGesture.SystemBack } }));
    }

    [Test]
    public void GestureOverridesCanRemapOrLeaveTheEventToThePlatform()
    {
        var router = new UiInputRouter(new ImmediateDispatcher(), gesture => gesture switch
        {
            UiInputGesture.Escape => UiInputAction.Refresh,
            UiInputGesture.MouseBack => null,
            _ => UiInputRouter.DefaultBinding(gesture),
        });
        var seen = new List<UiInputRequest>();
        using var tracker = new UiInputPressTracker(router, submit: input => { seen.Add(input); return ValueTask.CompletedTask; });
        Assert.That(tracker.Press(UiInputGesture.MouseBack, UiInputSource.Mouse), Is.False);
        Assert.That(tracker.Press(UiInputGesture.Escape, UiInputSource.Keyboard), Is.True);
        Assert.That(tracker.Release(UiInputGesture.Escape), Is.True);
        Assert.That(seen, Is.EqualTo(new[] { new UiInputRequest(UiInputAction.Refresh, UiInputSource.Keyboard) { Gesture = UiInputGesture.Escape } }));
        Assert.That(router.Resolve(UiInputGesture.AltRight), Is.EqualTo(UiInputAction.Forward));
    }

    [Test]
    public async Task EscapeDismissesLayersThenNavigatesBackWithoutChangingExplicitCancel()
    {
        var router = new UiInputRouter(new ImmediateDispatcher());
        await using var main = new UiNavigationScope(new Presenter(), new() { Mode = UiNavigationMode.History, HomePage = Page.At(0) });
        var childPresenter = new Presenter();
        var child = main.CreateChild(childPresenter, new() { Mode = UiNavigationMode.History });
        await main.NavigateAsync(Page.At(1));
        await main.NavigateAsync(Page.At(2));
        await child.NavigateAsync(Page.At(7));
        await child.NavigateAsync(Page.At(8));
        using var nested = router.RegisterNavigation(UiInputLayer.NestedScope, child);
        using var parent = router.RegisterNavigation(UiInputLayer.PageScope, main);
        using var home = router.RegisterHome(main);
        bool modalOpen = true, editorOpen = true;
        using var modal = router.Register(UiInputLayer.Modal, (_, _) =>
        {
            if (!modalOpen) return ValueTask.FromResult(default(UiInputOutcome));
            modalOpen = false;
            return ValueTask.FromResult(Handled);
        });
        using var focus = router.Register(UiInputLayer.Focus, (_, _) =>
        {
            if (!editorOpen) return ValueTask.FromResult(default(UiInputOutcome));
            editorOpen = false;
            return ValueTask.FromResult(Handled);
        });
        var escape = new UiInputRequest(router.Resolve(UiInputGesture.Escape)!.Value, UiInputSource.Keyboard)
            { Gesture = UiInputGesture.Escape };
        Assert.That(escape.Action, Is.EqualTo(UiInputAction.Back));
        Assert.That((await router.RouteAsync(escape)).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(modalOpen, Is.False);
        Assert.That(editorOpen, Is.True);
        Assert.That((await router.RouteAsync(escape)).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(editorOpen, Is.False);
        Assert.That(child.Snapshot.Current!.Page.Get(Page), Is.EqualTo(8));
        Assert.That((await router.RouteAsync(new(UiInputAction.Cancel))).Status, Is.EqualTo(UiInputStatus.NotHandled));
        Assert.That((await router.RouteAsync(escape)).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(child.Snapshot.Current!.Page.Get(Page), Is.EqualTo(7));
        childPresenter.AllowLeaving = false;
        Assert.That((await router.RouteAsync(escape)).Status, Is.EqualTo(UiInputStatus.Cancelled));
        Assert.That(main.Snapshot.Current!.Page.Get(Page), Is.EqualTo(2));
        childPresenter.AllowLeaving = true;
        Assert.That((await router.RouteAsync(escape)).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(main.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
        Assert.That((await router.RouteAsync(escape)).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(main.Snapshot.Current!.Page.Get(Page), Is.Zero);
    }

    [Test]
    public void EscapeHoldAndKeyboardRepeatNeverTriggerHomeOrDuplicateBack()
    {
        var clock = new FakeTimeProvider();
        var router = new UiInputRouter(new ImmediateDispatcher());
        var seen = new List<UiInputRequest>();
        using var tracker = new UiInputPressTracker(router, clock, submit: input =>
        {
            seen.Add(input);
            return ValueTask.CompletedTask;
        });
        Assert.That(tracker.Press(UiInputGesture.Escape, UiInputSource.Keyboard), Is.True);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.That(seen, Is.Empty);
        tracker.Press(UiInputGesture.Escape, UiInputSource.Keyboard, repeat: true);
        Assert.That(tracker.Release(UiInputGesture.Escape), Is.True);
        Assert.That(tracker.Release(UiInputGesture.Escape), Is.False);
        Assert.That(seen, Is.EqualTo(new[]
        {
            new UiInputRequest(UiInputAction.Back, UiInputSource.Keyboard) { Gesture = UiInputGesture.Escape }
        }));
    }

    private sealed class Presenter : IUiNavigationPresenter
    {
        public bool AllowLeaving { get; set; } = true;
        public List<UiNavigationAction> Confirmations { get; } = [];

        public ValueTask<bool> CanLeaveAsync(UiNavigationPresentation change, CancellationToken cancellationToken)
        {
            Confirmations.Add(change.Action);
            return ValueTask.FromResult(AllowLeaving);
        }

        public ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation change, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IUiNavigationActivation>(new Activation());

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private sealed class Activation : IUiNavigationActivation
        {
            public ValueTask ApplyAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
            public ValueTask RollbackAsync() => ValueTask.CompletedTask;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }
}
