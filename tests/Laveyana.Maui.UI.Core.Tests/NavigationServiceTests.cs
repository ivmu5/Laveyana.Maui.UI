using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Input;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class NavigationServiceTests
{
    private static readonly UiPageKey<int> Page = new("test.page");
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    [Test]
    public async Task NativeControlProgrammaticAndNamedScopeCommandsUseOneActiveBranch()
    {
        var router = new UiInputRouter(new ImmediateDispatcher());
        var root = new UiNavigationScope(new Presenter(), new() { HomePage = Page.At(0) });
        await using var service = new UiNavigationService(router, root);
        await root.NavigateAsync(Page.At(1));
        await service.NavigateAsync(Page.At(2));
        bool selected = true, otherSelected = false;
        var parentKey = new UiKey<UiNavigationScope>("parent");
        var childKey = new UiKey<UiNavigationScope>("child");
        var sibling = service.CreateScope(new("sibling"), new Presenter(), () => otherSelected);
        var parent = service.CreateScope(parentKey, new Presenter(), () => selected);
        await parent.NavigateAsync(Page.At(10));
        var child = service.CreateScope(childKey, new Presenter(), () => true, parent: parentKey);
        await child.NavigateAsync(Page.At(20));
        await service.NavigateAsync(Page.At(21), UiNavigationTarget.Scope(childKey));
        otherSelected = true;
        Assert.That((await sibling.NavigateAsync(Page.At(99))).Status, Is.EqualTo(UiNavigationStatus.Rejected));

        int closed = 0;
        using var overlay = router.Register(UiInputLayer.Overlay, (_, _) =>
            ValueTask.FromResult(closed++ == 0 ? new UiInputOutcome(UiInputStatus.Handled) : default));
        Assert.That((await router.RouteAsync(new(UiInputAction.Back, UiInputSource.Mouse))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(child.Snapshot.Current!.Page.Get(Page), Is.EqualTo(21));
        Assert.That((await service.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(child.Snapshot.Current!.Page.Get(Page), Is.EqualTo(20));
        Assert.That((await router.RouteAsync(new(UiInputAction.Back, UiInputSource.Control))).Navigation!.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
        Assert.That(sibling.Snapshot.Current, Is.Null);
        selected = false;
        otherSelected = false;
        Assert.That((await service.HomeAsync()).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(root.Snapshot.Current!.Page.Get(Page), Is.Zero);
    }

    [Test]
    public async Task QueueBoundsCancellationSupersessionAndBackOrderAreDeterministic()
    {
        var presenter = new Presenter();
        var root = new UiNavigationScope(presenter);
        await using var service = new UiNavigationService(new(new ImmediateDispatcher()), root, new() { Capacity = 4 });
        await root.NavigateAsync(Page.At(1));
        var entered = Signal();
        var release = Signal();
        presenter.Guard = async (change, token) =>
        {
            if (change.Next?.Page.Get(Page) == 2)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            }
            return true;
        };
        var first = root.NavigateAsync(Page.At(2));
        try
        {
            await entered.Task.WaitAsync(Deadline);
            var older = root.NavigateAsync(Page.At(3));
            var newer = root.NavigateAsync(Page.At(4));
            Assert.That((await older.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Superseded));
            using var cancel = new CancellationTokenSource();
            var cancelled = service.BackAsync(cancel.Token);
            var back1 = service.BackAsync();
            Assert.That(service.OutstandingCount, Is.EqualTo(4));
            Assert.That((await service.ForwardAsync()).Error?.Code, Is.EqualTo("navigation.capacity"));
            cancel.Cancel();
            Assert.That((await cancelled.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
            var back2 = service.BackAsync();
            release.TrySetResult();
            Assert.That((await first.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Applied));
            Assert.That((await newer.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Applied));
            Assert.That((await back1.WaitAsync(Deadline)).Snapshot.Current!.Page.Get(Page), Is.EqualTo(2));
            Assert.That((await back2.WaitAsync(Deadline)).Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
            Assert.That(root.Snapshot.History.Select(entry => entry.Page.Get(Page)), Is.EqualTo(new[] { 1, 2, 4 }));
            Assert.That(service.OutstandingCount, Is.Zero);
        }
        finally { release.TrySetResult(); }
    }

    [Test]
    public async Task ExplicitRootAndResultOperationsHonorModalAndDescendantGuards()
    {
        var root = new UiNavigationScope(new Presenter());
        var router = new UiInputRouter(new ImmediateDispatcher());
        await using var service = new UiNavigationService(router, root);
        await root.NavigateAsync(Page.At(1));
        var childPresenter = new Presenter();
        var child = service.CreateScope(new("editor"), childPresenter, () => true);
        await child.NavigateAsync(Page.At(10));
        childPresenter.Guard = (_, _) => ValueTask.FromResult(false);
        var rejected = await root.NavigateAsync(Page.At(2));
        Assert.That(rejected.Status, Is.EqualTo(UiNavigationStatus.Rejected));
        Assert.That(root.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
        childPresenter.Guard = null;

        var modal = router.Register(UiInputLayer.Modal, (_, _) => ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Handled)));
        Assert.That((await root.NavigateAsync(Page.At(2))).Status, Is.EqualTo(UiNavigationStatus.Rejected));
        Assert.That(root.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
        modal.Dispose();
        var opened = await child.OpenForResultAsync<int, string>(Page, 11);
        Assert.That(opened.Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(service.OutstandingCount, Is.Zero);
        Assert.That(opened.Value.Completion.IsCompleted, Is.False);
        using (router.Register(UiInputLayer.Modal, (_, _) => ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Handled))))
        {
            Assert.That((await opened.Value.CompleteAsync("blocked")).Status, Is.EqualTo(UiNavigationStatus.Rejected));
            Assert.That(opened.Value.Completion.IsCompleted, Is.False);
        }
        Assert.That((await opened.Value.CompleteAsync("selected")).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await opened.Value.Completion.WaitAsync(Deadline)).Value, Is.EqualTo("selected"));
    }

    [Test]
    public async Task SelectionChangesDuringPreparationSupersedeRatherThanLeavingTheWrongScope()
    {
        var root = new UiNavigationScope(new Presenter());
        await using var service = new UiNavigationService(new(new ImmediateDispatcher()), root);
        await root.NavigateAsync(Page.At(1));
        bool selected = true;
        var presenter = new Presenter();
        var child = service.CreateScope(new("child"), presenter, () => selected);
        await child.NavigateAsync(Page.At(10));
        await child.NavigateAsync(Page.At(11));
        var entered = Signal();
        var release = Signal();
        presenter.Preparing = async (_, token) => { entered.TrySetResult(); await release.Task.WaitAsync(token); };
        var back = service.BackAsync();
        try
        {
            await entered.Task.WaitAsync(Deadline);
            selected = false;
        }
        finally { release.TrySetResult(); }
        Assert.That((await back.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Superseded));
        Assert.That(child.Snapshot.Current!.Page.Get(Page), Is.EqualTo(11));
        Assert.That(root.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
    }

    [Test]
    public async Task ReentrantInputAndChangedCallbacksFailImmediatelyAndDeferredNavigationUsesTheSameAdmission()
    {
        var presenter = new Presenter();
        var root = new UiNavigationScope(presenter);
        var router = new UiInputRouter(new ImmediateDispatcher());
        await using var service = new UiNavigationService(router, root, new() { Capacity = 1 });
        UiNavigationOutcome? nested = null;
        using var focus = router.Register(UiInputLayer.Focus, async (_, _) =>
        {
            nested = await service.BackAsync().WaitAsync(Deadline);
            return default;
        });
        var changed = new List<UiNavigationOutcome>();
        root.Changed += (_, _) => changed.Add(service.BackAsync().GetAwaiter().GetResult());
        bool deferred = false;
        presenter.Applying = (change, _) =>
        {
            if (change.Next!.Page.Get(Page) == 1) deferred = root.TryDeferNavigate(Page.At(2));
            return ValueTask.CompletedTask;
        };
        var result = await root.NavigateAsync(Page.At(1)).WaitAsync(Deadline);
        Assert.That(result.Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(deferred, Is.True);
        Assert.That(nested?.Error?.Code, Is.EqualTo("navigation.reentrant"));
        Assert.That(changed.Count, Is.EqualTo(2));
        Assert.That(changed.All(item => item.Error?.Code == "navigation.reentrant"), Is.True);
        Assert.That(root.Snapshot.Current!.Page.Get(Page), Is.EqualTo(2));
        Assert.That(service.OutstandingCount, Is.Zero);
    }

    [Test]
    public async Task ShutdownCancelsPendingCommandsAndJoinsTheExecutingConfirmationAndChildren()
    {
        var presenter = new Presenter();
        var childPresenter = new Presenter();
        var root = new UiNavigationScope(presenter);
        var router = new UiInputRouter(new ImmediateDispatcher());
        await using var service = new UiNavigationService(router, root);
        await root.NavigateAsync(Page.At(1));
        service.CreateScope(new("child"), childPresenter, () => false);
        var entered = Signal();
        presenter.Guard = async (_, token) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return true;
        };
        var first = root.NavigateAsync(Page.At(2));
        await entered.Task.WaitAsync(Deadline);
        var pending = service.BackAsync();
        service.RequestStop();
        service.RequestStop();
        Assert.That((await pending.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        Assert.That((await first.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        await service.DisposeAsync().AsTask().WaitAsync(Deadline);
        await root.DisposeAsync().AsTask().WaitAsync(Deadline);
        Assert.That(presenter.Closed, Is.EqualTo(1));
        Assert.That(childPresenter.Closed, Is.EqualTo(1));
        Assert.That(service.OutstandingCount, Is.Zero);
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Cancelled));
    }

    [Test]
    public async Task PlatformFallbackIsReservedForSystemCommandsAndManagedRegistrationIsExclusive()
    {
        var router = new UiInputRouter(new ImmediateDispatcher());
        var root = new UiNavigationScope(new Presenter());
        await using var service = new UiNavigationService(router, root);
        int platform = 0;
        using var fallback = router.Register(UiInputLayer.Platform, (_, _) =>
        {
            platform++;
            return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Handled));
        });
        Assert.That((await service.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.NotHandled));
        Assert.That((await router.RouteAsync(new(UiInputAction.Back, UiInputSource.Mouse))).Status, Is.EqualTo(UiInputStatus.NotHandled));
        Assert.That((await router.RouteAsync(new(UiInputAction.Back, UiInputSource.SystemBack))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(platform, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => router.RegisterNavigation(UiInputLayer.PageScope, root));
        Assert.Throws<InvalidOperationException>(() => root.CreateChild(new Presenter()));
    }

    [Test]
    public async Task ConfigurationCreatesIndependentWindowsAndConfiguresScopeHistoryAndHoldBindings()
    {
        var key = new UiKey<UiNavigationScope>("library");
        var builder = new UiNavigationConfigurationBuilder()
            .Root(scope => scope.StartWith(Page.At(1)).Home(Page.At(0)))
            .Scope(key, scope => scope.HistoryLimit(2).UseStack())
            .Capacity(3)
            .Input(input => input.Bind(UiInputGesture.AltRight, UiInputAction.Refresh)
                .Hold(UiInputGesture.MouseBack, UiInputAction.Home, TimeSpan.FromMilliseconds(250)));
        var configuration = builder.Build();
        builder.Root(scope => scope.StartWith(Page.At(99)));
        var router = configuration.CreateInputRouter(new ImmediateDispatcher());
        await using var first = configuration.CreateService(router, new Presenter());
        await using var second = configuration.CreateService(configuration.CreateInputRouter(new ImmediateDispatcher()), new Presenter());
        await first.Root.StartAsync();
        await second.Root.StartAsync();
        await first.Root.NavigateAsync(Page.At(2));
        Assert.That(second.Root.Snapshot.Current!.Page.Get(Page), Is.EqualTo(1));
        var scope = first.CreateScope(key, new Presenter(), () => true);
        for (int i = 3; i <= 5; i++) await scope.NavigateAsync(Page.At(i));
        Assert.That(scope.Snapshot.History.Count, Is.EqualTo(2));
        Assert.That((await scope.BackAsync()).Snapshot.History.Count, Is.EqualTo(1));
        Assert.That(router.Resolve(UiInputGesture.AltRight), Is.EqualTo(UiInputAction.Refresh));

        var clock = new FakeTimeProvider();
        var seen = new List<UiInputRequest>();
        using var presses = new UiInputPressTracker(router, clock, submit: input =>
        { seen.Add(input); return ValueTask.CompletedTask; });
        presses.Press(UiInputGesture.MouseBack, UiInputSource.Mouse);
        clock.Advance(TimeSpan.FromMilliseconds(249));
        Assert.That(seen, Is.Empty);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        presses.Release(UiInputGesture.MouseBack);
        Assert.That(seen.Select(input => input.Action), Is.EqualTo(new[] { UiInputAction.Home }));
    }

    [Test]
    public async Task ManagedTabsRetainIndependentHistoryAndRouteOnlyTheSelectedTab()
    {
        var root = new UiNavigationScope(new Presenter());
        await using var service = new UiNavigationService(new(new ImmediateDispatcher()), root);
        await root.NavigateAsync(Page.At(0));
        await using var tabs = new UiNavigationTabs(service, new("tabs"), new Presenter(), () => true);
        var first = tabs.Add(Page.At(1), new Presenter());
        var second = tabs.Add(Page.At(2), new Presenter());
        await tabs.SelectAsync(Page.At(1));
        await first.NavigateAsync(Page.At(10));
        await first.NavigateAsync(Page.At(11));
        await tabs.SelectAsync(Page.At(2));
        await second.NavigateAsync(Page.At(20));
        await second.NavigateAsync(Page.At(21));
        Assert.That((await service.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(second.Snapshot.Current!.Page.Get(Page), Is.EqualTo(20));
        Assert.That(first.Snapshot.Current!.Page.Get(Page), Is.EqualTo(11));
        await tabs.SelectAsync(Page.At(1));
        Assert.That(tabs.ActiveScope, Is.SameAs(first));
    }

    [Test, Repeat(32)]
    public async Task ManagedStopFromGuardPreventsPreparationEvenBeforeLinkedCancellationArrives()
    {
        var presenter = new Presenter();
        var root = new UiNavigationScope(presenter);
        await using var service = new UiNavigationService(new(new ImmediateDispatcher()), root);
        await root.NavigateAsync(Page.At(1));
        int prepared = 0;
        presenter.Preparing = (_, _) =>
        {
            prepared++;
            return ValueTask.CompletedTask;
        };
        presenter.Guard = (_, _) =>
        {
            service.RequestStop();
            return ValueTask.FromResult(true);
        };
        var result = await service.NavigateAsync(Page.At(2)).WaitAsync(Deadline);
        Assert.That(result.Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        Assert.That(prepared, Is.Zero);
        await service.DisposeAsync().AsTask().WaitAsync(Deadline);
        Assert.That(presenter.Closed, Is.EqualTo(1));
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Presenter : IUiNavigationPresenter
    {
        internal Func<UiNavigationPresentation, CancellationToken, ValueTask<bool>>? Guard;
        internal Func<UiNavigationPresentation, CancellationToken, ValueTask>? Preparing, Applying;
        internal int Closed;
        public ValueTask<bool> CanLeaveAsync(UiNavigationPresentation change, CancellationToken token) =>
            Guard?.Invoke(change, token) ?? ValueTask.FromResult(true);
        public async ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation change, CancellationToken token)
        {
            if (Preparing is { } prepare) await prepare(change, token);
            return new Activation(this, change);
        }
        public ValueTask DisposeAsync() { Closed++; return ValueTask.CompletedTask; }

        private sealed class Activation(Presenter presenter, UiNavigationPresentation change) : IUiNavigationActivation
        {
            public ValueTask ApplyAsync(CancellationToken token) => presenter.Applying?.Invoke(change, token) ?? ValueTask.CompletedTask;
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
