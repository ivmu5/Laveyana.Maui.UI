using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Input;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class NavigationScopeTests
{
    private static readonly UiPageKey<int> Track = new("track");
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    [Repeat(5)]
    public async Task CallerCancellationPreventsCommitWhileLinkedCancellationIsDelayed(bool managed, bool applying)
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        await using var service = managed ? new UiNavigationService(new(new InlineOwner()), scope) : null;
        await scope.NavigateAsync(Track.At(1));
        var before = scope.Snapshot;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseTransition = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async ValueTask HoldTransition(UiNavigationPresentation _, CancellationToken token)
        {
            entered.TrySetResult();
            await releaseTransition.Task;
            Assert.That(token.IsCancellationRequested, Is.False, "The linked callback should still be waiting.");
        }

        if (applying) presenter.OnApply = HoldTransition;
        else presenter.OnPrepare = HoldTransition;
        using var caller = new CancellationTokenSource();
        var pending = scope.NavigateAsync(Track.At(2), cancellationToken: caller.Token);
        await entered.Task.WaitAsync(Deadline);

        // Token callbacks run in LIFO order. Hold the newest callback ahead of the linked source.
        var cancellationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCancellation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var blocker = caller.Token.UnsafeRegister(_ =>
        {
            cancellationStarted.TrySetResult();
            releaseCancellation.Task.Wait(Deadline);
        }, null);
        var cancellation = caller.CancelAsync();
        try
        {
            await cancellationStarted.Task.WaitAsync(Deadline);
            releaseTransition.TrySetResult();
            Assert.That((await pending.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
            Assert.That(scope.Snapshot, Is.SameAs(before));
            Assert.That(presenter.Active, Is.SameAs(before.Current));
            Assert.That(presenter.RolledBack, Is.EqualTo(applying ? 1 : 0));
        }
        finally
        {
            releaseTransition.TrySetResult();
            releaseCancellation.TrySetResult();
            await cancellation.WaitAsync(Deadline);
        }
    }

    private sealed class InlineOwner : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }

    [Test]
    public async Task BackAtTheRootInsertsHomeAndForwardAndNewBranchesRemainPredictable()
    {
        await using var scope = new UiNavigationScope(new Presenter(), new() { StartPage = Track.At(1), HomePage = Track.At(0), HistoryLimit = 3 });
        Assert.That((await scope.StartAsync()).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await scope.StartAsync()).Status, Is.EqualTo(UiNavigationStatus.Unchanged));
        await scope.NavigateAsync(Track.At(2));
        await scope.BackAsync();
        Assert.That(scope.Snapshot.Current!.Page.Get(Track), Is.EqualTo(1));
        await scope.BackAsync();

        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 0, 1, 2 }));
        Assert.That(scope.Snapshot.Position, Is.Zero);
        Assert.That(scope.CanGoBack, Is.False);
        Assert.That(scope.CanGoForward, Is.True);
        Assert.That((await scope.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.NotHandled));
        await scope.ForwardAsync();
        await scope.ForwardAsync();
        await scope.HomeAsync();
        Assert.That(scope.Snapshot.Position, Is.Zero);
        await scope.ForwardAsync();
        await scope.NavigateAsync(Track.At(3));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 0, 1, 3 }));
        Assert.That((await scope.ForwardAsync()).Status, Is.EqualTo(UiNavigationStatus.NotHandled));
    }

    [Test]
    public async Task ReplaceBackToRefreshResetAndHistoryLimitsUseStableEntries()
    {
        await using var scope = new UiNavigationScope(new Presenter(), new() { StartPage = Track.At(1), HistoryLimit = 3 });
        await scope.StartAsync();
        await scope.NavigateAsync(Track.At(2));
        var second = scope.Snapshot.Current!.Id;
        await scope.NavigateAsync(Track.At(3));
        await scope.NavigateAsync(Track.At(4));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 2, 3, 4 }));
        await scope.BackToAsync(Track.At(2));
        Assert.That(scope.Snapshot.Current!.Id, Is.EqualTo(second));
        await scope.RefreshAsync();
        Assert.That(scope.Snapshot.Current!.Id, Is.EqualTo(second));
        Assert.That(scope.CanGoForward, Is.True);
        await scope.ReplaceAsync(Track.At(5));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 5 }));
        Assert.That((await scope.BackToAsync(Track.At(2))).Status, Is.EqualTo(UiNavigationStatus.NotHandled));
        await scope.ResetAsync();
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public async Task AddressesCompareParametersAndReuseSelectsTheNearestMatchingEntry()
    {
        var artist = new UiPageKey<string>("artist", StringComparer.OrdinalIgnoreCase);
        var rival = new UiPageKey<string>("artist");
        Assert.That(artist.At("BAND"), Is.EqualTo(artist.At("band")));
        Assert.That(artist.At("BAND").GetHashCode(), Is.EqualTo(artist.At("band").GetHashCode()));
        Assert.That(artist.At("BAND"), Is.Not.EqualTo(rival.At("BAND")));
        Assert.Throws<ArgumentException>(() => artist.At("band").Get(rival));

        await using var scope = new UiNavigationScope(new Presenter());
        await scope.NavigateAsync(Track.At(1));
        var first = scope.Snapshot.Current!.Id;
        await scope.NavigateAsync(Track.At(2));
        await scope.NavigateAsync(Track.At(1), UiNavigationReuse.AlwaysNew);
        var duplicate = scope.Snapshot.Current!.Id;
        Assert.That(duplicate, Is.Not.EqualTo(first));
        Assert.That((await scope.NavigateAsync(Track.At(1), UiNavigationReuse.SingleTop)).Status, Is.EqualTo(UiNavigationStatus.Unchanged));
        await scope.NavigateAsync(Track.At(3));
        Assert.That((await scope.NavigateAsync(Track.At(1), UiNavigationReuse.SingleInScope)).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(scope.Snapshot.Current!.Id, Is.EqualTo(duplicate));
        Assert.That(scope.CanGoForward, Is.True);
    }

    [TestCase(UiNavigationMode.Selection, 3, 1)]
    [TestCase(UiNavigationMode.Stack, 2, 2)]
    public async Task SelectionAndStackDoNotRetainForwardHistory(UiNavigationMode mode, int active, int count)
    {
        await using var scope = new UiNavigationScope(new Presenter(), new() { Mode = mode });
        await scope.NavigateAsync(Track.At(1));
        await scope.NavigateAsync(Track.At(2));
        await scope.NavigateAsync(Track.At(3));
        await scope.BackAsync();
        Assert.That(scope.Snapshot.Current!.Page.Get(Track), Is.EqualTo(active));
        Assert.That(scope.Snapshot.History, Has.Count.EqualTo(count));
        Assert.That((await scope.ForwardAsync()).Status, Is.EqualTo(UiNavigationStatus.NotHandled));
    }

    [TestCase(UiNavigationHomePolicy.ClearHistory, 1)]
    [TestCase(UiNavigationHomePolicy.Navigate, 3)]
    public async Task HomeCanResetTheScopeOrNavigateNormally(UiNavigationHomePolicy policy, int count)
    {
        await using var scope = new UiNavigationScope(new Presenter(), new() { HomePage = Track.At(0), HomePolicy = policy });
        await scope.NavigateAsync(Track.At(1));
        await scope.NavigateAsync(Track.At(2));
        await scope.HomeAsync();
        Assert.That(scope.Snapshot.Current!.Page.Get(Track), Is.Zero);
        Assert.That(scope.Snapshot.History, Has.Count.EqualTo(count));
    }

    [Test]
    public async Task TabsHaveIndependentHistoriesAndCloseWithTheSelection()
    {
        var tabPresenter = new Presenter();
        var firstPresenter = new Presenter();
        var secondPresenter = new Presenter();
        await using var tabs = new UiNavigationTabs(tabPresenter);
        var first = tabs.Add(Track.At(1), firstPresenter);
        var second = tabs.Add(Track.At(2), secondPresenter);
        Assert.That((await tabs.SelectAsync(Track.At(3))).Status, Is.EqualTo(UiNavigationStatus.NotHandled));
        await tabs.SelectAsync(Track.At(1));
        Assert.That(tabs.ActiveScope, Is.SameAs(first));
        await first.NavigateAsync(Track.At(10));
        await first.NavigateAsync(Track.At(11));
        await tabs.SelectAsync(Track.At(2));
        Assert.That(tabs.ActiveScope, Is.SameAs(second));
        await second.NavigateAsync(Track.At(20));
        await tabs.SelectAsync(Track.At(1));
        Assert.That(first.Snapshot.History, Has.Count.EqualTo(2));
        Assert.That(second.Snapshot.History, Has.Count.EqualTo(1));

        await tabs.DisposeAsync();
        Assert.That(firstPresenter.Closed, Is.EqualTo(1));
        Assert.That(secondPresenter.Closed, Is.EqualTo(1));
        Assert.That(tabPresenter.Closed, Is.EqualTo(1));
    }

    [Test]
    public async Task WaitingForConfirmationDoesNotHoldTheCommitGateAndStaleWorkDoesNotActivate()
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        await scope.NavigateAsync(Track.At(1));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        presenter.Guard = async (change, stopping) =>
        {
            if (change.Next?.Page.Get(Track) == 2)
            {
                entered.TrySetResult();
                return await answer.Task.WaitAsync(stopping);
            }
            return true;
        };

        var pending = scope.NavigateAsync(Track.At(2));
        try
        {
            await entered.Task.WaitAsync(Deadline);
            Assert.That((await scope.NavigateAsync(Track.At(3)).WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Applied));
        }
        finally { answer.TrySetResult(true); }

        Assert.That((await pending.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Superseded));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(presenter.Prepared, Is.EqualTo(2));
    }

    [Test]
    public async Task ConcurrentCommitsSerializeAndDisposeTheStalePreparation()
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        await scope.NavigateAsync(Track.At(1));
        var applying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        presenter.OnApply = async (change, stopping) =>
        {
            if (change.Next?.Page.Get(Track) != 2) return;
            applying.TrySetResult();
            await release.Task.WaitAsync(stopping);
        };
        presenter.OnPrepare = (change, _) =>
        {
            if (change.Next?.Page.Get(Track) == 3) ready.TrySetResult();
            return ValueTask.CompletedTask;
        };

        var first = scope.NavigateAsync(Track.At(2));
        Task<UiNavigationOutcome>? second = null;
        try
        {
            await applying.Task.WaitAsync(Deadline);
            second = scope.NavigateAsync(Track.At(3));
            await ready.Task.WaitAsync(Deadline);
            Assert.That(second.IsCompleted, Is.False);
        }
        finally { release.TrySetResult(); }

        Assert.That((await first).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await second!).Status, Is.EqualTo(UiNavigationStatus.Superseded));
        Assert.That(presenter.DisposedPreparations, Is.EqualTo(3));
        Assert.That(presenter.Active?.Page.Get(Track), Is.EqualTo(2));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public async Task FailureCancellationAndRejectionPreserveTheActivePresentation()
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        await scope.NavigateAsync(Track.At(1));
        var original = scope.Snapshot;
        presenter.Guard = (_, _) => ValueTask.FromResult(false);
        Assert.That((await scope.HomeAsync()).Status, Is.EqualTo(UiNavigationStatus.NotHandled));
        Assert.That((await scope.NavigateAsync(Track.At(2))).Status, Is.EqualTo(UiNavigationStatus.Rejected));

        presenter.Guard = null;
        presenter.OnPrepare = (_, _) => throw new InvalidOperationException("The view could not be created.");
        Assert.That((await scope.NavigateAsync(Track.At(2))).Status, Is.EqualTo(UiNavigationStatus.Failed));
        presenter.OnPrepare = null;
        presenter.OnApply = (_, _) => throw new InvalidOperationException("The presentation failed after swapping.");
        Assert.That((await scope.NavigateAsync(Track.At(2))).Status, Is.EqualTo(UiNavigationStatus.Failed));
        Assert.That(presenter.RolledBack, Is.EqualTo(1));

        presenter.OnApply = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        presenter.Guard = async (_, stopping) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, stopping);
            return true;
        };
        using var cancel = new CancellationTokenSource();
        var pending = scope.NavigateAsync(Track.At(2), cancellationToken: cancel.Token);
        await entered.Task.WaitAsync(Deadline);
        await cancel.CancelAsync();
        Assert.That((await pending.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        Assert.That(scope.Snapshot, Is.SameAs(original));
        Assert.That(presenter.Active, Is.SameAs(original.Current));
    }

    [Test]
    public async Task TemporaryResultClosesOnceAndRetainsTheOriginalForwardBranch()
    {
        await using var scope = new UiNavigationScope(new Presenter());
        await scope.NavigateAsync(Track.At(1));
        await scope.NavigateAsync(Track.At(2));
        await scope.BackAsync();
        var cursor = scope.Snapshot.Current!.Id;
        var opened = await scope.OpenForResultAsync<int, string>(Track, 77);
        var handle = opened.Value;
        Assert.That(scope.Snapshot.Temporary!.GetResult<string>(), Is.SameAs(handle));
        Assert.That(handle.Completion.IsCompleted, Is.False);
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1, 2 }));

        Assert.That((await handle.CompleteAsync("selected")).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await handle.CancelAsync()).Status, Is.EqualTo(UiNavigationStatus.NotHandled));
        Assert.That((await handle.Completion.WaitAsync(Deadline)).Value, Is.EqualTo("selected"));
        Assert.That(scope.Snapshot.Current!.Id, Is.EqualTo(cursor));
        Assert.That(scope.CanGoForward, Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancellationDuringResultCloseKeepsTheSessionAvailableForRetry(bool managed)
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        await using var service = managed ? new UiNavigationService(new(new InlineOwner()), scope) : null;
        await scope.NavigateAsync(Track.At(1));
        var result = (await scope.OpenForResultAsync<int, string>(Track, 2)).Value;
        var before = scope.Snapshot;
        using var caller = new CancellationTokenSource();
        presenter.OnApply = (_, _) =>
        {
            caller.Cancel();
            return ValueTask.CompletedTask;
        };

        var cancelled = await result.CompleteAsync("discarded", caller.Token).WaitAsync(Deadline);

        Assert.That(cancelled.Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        Assert.That(scope.Snapshot, Is.SameAs(before));
        Assert.That(presenter.Active, Is.SameAs(before.Current));
        Assert.That(result.Completion.IsCompleted, Is.False);
        presenter.OnApply = null;
        Assert.That((await result.CompleteAsync("accepted").WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await result.Completion.WaitAsync(Deadline)).Value, Is.EqualTo("accepted"));
    }

    [Test]
    public async Task NavigationAndShutdownCancelOutstandingResultsAndHistoryResultsCanClose()
    {
        await using var scope = new UiNavigationScope(new Presenter());
        await scope.NavigateAsync(Track.At(1));
        var first = (await scope.OpenForResultAsync<int, int>(Track, 5)).Value;
        await scope.BackAsync();
        Assert.That((await first.Completion.WaitAsync(Deadline)).Status, Is.EqualTo(UiResultStatus.Cancelled));

        var inHistory = (await scope.OpenForResultAsync<int, int>(Track, 7, UiNavigationResultMode.History)).Value;
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1, 7 }));
        await inHistory.CompleteAsync(9);
        Assert.That((await inHistory.Completion).Value, Is.EqualTo(9));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1 }));

        var closing = (await scope.OpenForResultAsync<int, int>(Track, 8)).Value;
        await scope.DisposeAsync();
        Assert.That((await closing.Completion.WaitAsync(Deadline)).Status, Is.EqualTo(UiResultStatus.Cancelled));
    }

    [Test]
    public async Task ScopeShutdownCancelsAndJoinsAWaitingConfirmation()
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        await scope.NavigateAsync(Track.At(1));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        presenter.Guard = async (_, stopping) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, stopping);
            return true;
        };
        var leaving = scope.NavigateAsync(Track.At(2));
        await entered.Task.WaitAsync(Deadline);
        await scope.DisposeAsync().AsTask().WaitAsync(Deadline);

        Assert.That((await leaving).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        Assert.That(presenter.Closed, Is.EqualTo(1));
        Assert.That(scope.Snapshot.Current, Is.Null);
    }

    [Test]
    public async Task AReentrantObserverKeepsNotificationsInCommitOrder()
    {
        await using var scope = new UiNavigationScope(new Presenter());
        var revisions = new List<long>();
        Task<UiNavigationOutcome>? nested = null;
        scope.Changed += (_, snapshot) =>
        {
            revisions.Add(snapshot.Revision);
            if (snapshot.Revision == 1) nested = scope.NavigateAsync(Track.At(2));
        };

        Assert.That((await scope.NavigateAsync(Track.At(1))).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await nested!.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(revisions, Is.EqualTo(new[] { 1L, 2L }));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1, 2 }));
    }

    [TestCase("guard")]
    [TestCase("prepare")]
    [TestCase("apply")]
    [TestCase("rollback")]
    [TestCase("cleanup")]
    public async Task PresenterCallbacksRejectNestedNavigationAndShutdownWithoutHanging(string phase)
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        await using var other = new UiNavigationScope(new Presenter());
        await scope.NavigateAsync(Track.At(1));
        int calls = 0;
        async ValueTask Check()
        {
            calls++;
            var nested = await scope.NavigateAsync(Track.At(3)).WaitAsync(Deadline);
            Assert.That(nested.Status, Is.EqualTo(UiNavigationStatus.Failed));
            Assert.That(nested.Error?.Code, Is.EqualTo("navigation.reentrant"));
            Assert.That((await other.NavigateAsync(Track.At(4)).WaitAsync(Deadline)).Error?.Code,
                Is.EqualTo("navigation.reentrant"));
            Assert.Throws<InvalidOperationException>(() => scope.DisposeAsync());
        }
        switch (phase)
        {
            case "guard": presenter.Guard = async (_, _) => { await Check(); return true; }; break;
            case "prepare": presenter.OnPrepare = (_, _) => Check(); break;
            case "apply": presenter.OnApply = (_, _) => Check(); break;
            case "rollback":
                presenter.OnApply = (_, _) => throw new InvalidOperationException("apply failed");
                presenter.OnRollback = Check;
                break;
            case "cleanup": presenter.OnCleanup = Check; break;
        }
        var result = await scope.NavigateAsync(Track.At(2)).WaitAsync(Deadline);
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(result.Status, Is.EqualTo(phase == "rollback" ? UiNavigationStatus.Failed : UiNavigationStatus.Applied));
        Assert.That(scope.Snapshot.Current!.Page.Get(Track), Is.EqualTo(phase == "rollback" ? 1 : 2));
        Assert.That(scope.LastCallbackError, Is.Null);
        presenter.Guard = null;
        presenter.OnApply = presenter.OnPrepare = null;
        presenter.OnRollback = presenter.OnCleanup = null;
        Assert.That((await scope.NavigateAsync(Track.At(5))).Status, Is.EqualTo(UiNavigationStatus.Applied));
    }

    [Test]
    public async Task CallbackGuardSurvivesDispatcherWithoutNativeExecutionContextFlow()
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        var dispatcher = new NonFlowingDispatcher();
        UiNavigationOutcome? nested = null;
        presenter.OnApply = async (_, token) =>
        {
            await dispatcher.InvokeAsync(() =>
            {
                nested = scope.NavigateAsync(Track.At(9), cancellationToken: token).WaitAsync(Deadline).GetAwaiter().GetResult();
                Assert.Throws<InvalidOperationException>(() => scope.DisposeAsync());
            }, token);
        };
        Assert.That((await scope.NavigateAsync(Track.At(1)).WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(nested?.Error?.Code, Is.EqualTo("navigation.reentrant"));
    }

    [Test, Repeat(32)]
    public async Task RequestStopFromGuardCancelsAdmissionAndExternalJoinClosesChildrenOnce()
    {
        var presenter = new Presenter();
        var childPresenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        var child = scope.CreateChild(childPresenter);
        await scope.NavigateAsync(Track.At(1));
        presenter.Guard = (_, _) =>
        {
            scope.RequestStop();
            scope.RequestStop();
            return ValueTask.FromResult(true);
        };
        Assert.That((await scope.NavigateAsync(Track.At(2)).WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        Assert.That(presenter.Prepared, Is.EqualTo(1), "A stopped scope must not prepare a new activation.");
        await Task.WhenAll(scope.DisposeAsync().AsTask(), scope.DisposeAsync().AsTask()).WaitAsync(Deadline);
        Assert.That(presenter.Closed, Is.EqualTo(1));
        Assert.That(childPresenter.Closed, Is.EqualTo(1));
        Assert.That((await child.NavigateAsync(Track.At(3))).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        Assert.That((await scope.NavigateAsync(Track.At(3))).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
    }

    [Test]
    public async Task ShutdownPresenterCannotJoinItselfAndRequestStopIsIdempotent()
    {
        var presenter = new Presenter();
        var scope = new UiNavigationScope(presenter);
        presenter.OnClose = () =>
        {
            scope.RequestStop();
            Assert.Throws<InvalidOperationException>(() => scope.DisposeAsync());
            return ValueTask.CompletedTask;
        };
        await scope.DisposeAsync().AsTask().WaitAsync(Deadline);
        Assert.That(presenter.Closed, Is.EqualTo(1));
        Assert.That(scope.LastCallbackError, Is.Null);
    }

    [Test]
    public async Task DeferredNavigationRunsAfterCommitAndCleanupAndCannotChainIndefinitely()
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        var revisions = new List<long>();
        scope.Changed += (_, snapshot) => revisions.Add(snapshot.Revision);
        bool deferred = false, duplicate = true, chained = true;
        presenter.OnApply = (change, _) =>
        {
            if (change.Next!.Page.Get(Track) == 1)
            {
                deferred = scope.TryDeferNavigate(Track.At(2));
                duplicate = scope.TryDeferNavigate(Track.At(3));
            }
            else
            {
                Assert.That(presenter.DisposedPreparations, Is.EqualTo(1));
                chained = scope.TryDeferNavigate(Track.At(3));
            }
            return ValueTask.CompletedTask;
        };
        Assert.That(scope.TryDeferNavigate(Track.At(1)), Is.False);
        var result = await scope.NavigateAsync(Track.At(1)).WaitAsync(Deadline);
        Assert.That(result.Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(result.Snapshot.Current!.Page.Get(Track), Is.EqualTo(1));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(revisions, Is.EqualTo(new long[] { 1, 2 }));
        Assert.That(deferred, Is.True);
        Assert.That(duplicate, Is.False);
        Assert.That(chained, Is.False);
    }

    [Test]
    public async Task DeferredRequestIsDroppedOnFailureAndOnNewerObserverCommit()
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        presenter.OnApply = (_, _) =>
        {
            Assert.That(scope.TryDeferNavigate(Track.At(2)), Is.True);
            throw new InvalidOperationException("rejected apply");
        };
        Assert.That((await scope.NavigateAsync(Track.At(1))).Status, Is.EqualTo(UiNavigationStatus.Failed));
        Assert.That(scope.Snapshot.Current, Is.Null);
        presenter.OnApply = (change, _) =>
        {
            if (change.Next!.Page.Get(Track) == 1) Assert.That(scope.TryDeferNavigate(Track.At(2)), Is.True);
            return ValueTask.CompletedTask;
        };
        scope.Changed += (_, snapshot) =>
        {
            if (snapshot.Revision == 1) scope.NavigateAsync(Track.At(3)).GetAwaiter().GetResult();
        };
        Assert.That((await scope.NavigateAsync(Track.At(1))).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1, 3 }));
    }

    [Test]
    public async Task CapturedCallbackContextStopsBeingActiveAfterTransition()
    {
        var presenter = new Presenter();
        await using var scope = new UiNavigationScope(presenter);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<UiNavigationOutcome>? later = null;
        presenter.OnApply = (_, _) =>
        {
            later = Task.Run(async () => { await release.Task; return await scope.NavigateAsync(Track.At(2)); });
            return ValueTask.CompletedTask;
        };
        await scope.NavigateAsync(Track.At(1));
        presenter.OnApply = null;
        release.TrySetResult();
        Assert.That((await later!.WaitAsync(Deadline)).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(PageNumbers(scope), Is.EqualTo(new[] { 1, 2 }));
    }

    private sealed class NonFlowingDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => true;
        public bool TryDispatch(Action callback)
        {
            using (ExecutionContext.SuppressFlow()) _ = Task.Run(callback);
            return true;
        }
    }

    private static int[] PageNumbers(UiNavigationScope scope) =>
        scope.Snapshot.History.Select(entry => entry.Page.Get(Track)).ToArray();

    private sealed class Presenter : IUiNavigationPresenter
    {
        internal Func<UiNavigationPresentation, CancellationToken, ValueTask<bool>>? Guard;
        internal Func<UiNavigationPresentation, CancellationToken, ValueTask>? OnPrepare;
        internal Func<UiNavigationPresentation, CancellationToken, ValueTask>? OnApply;
        internal Func<ValueTask>? OnRollback, OnCleanup, OnClose;
        internal UiNavigationEntry? Active;
        internal int Prepared;
        internal int DisposedPreparations;
        internal int RolledBack;
        internal int Closed;

        public ValueTask<bool> CanLeaveAsync(UiNavigationPresentation transition, CancellationToken cancellationToken) =>
            Guard?.Invoke(transition, cancellationToken) ?? ValueTask.FromResult(true);

        public async ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation transition, CancellationToken cancellationToken)
        {
            if (OnPrepare is { } preparing) await preparing(transition, cancellationToken);
            Interlocked.Increment(ref Prepared);
            return new Activation(this, transition);
        }

        public ValueTask DisposeAsync()
        {
            Closed++;
            Active = null;
            return OnClose?.Invoke() ?? ValueTask.CompletedTask;
        }

        private sealed class Activation(Presenter owner, UiNavigationPresentation presentation) : IUiNavigationActivation
        {
            public async ValueTask ApplyAsync(CancellationToken cancellationToken)
            {
                owner.Active = presentation.Next;
                if (owner.OnApply is { } apply) await apply(presentation, cancellationToken);
            }

            public ValueTask RollbackAsync()
            {
                owner.Active = presentation.Previous;
                owner.RolledBack++;
                return owner.OnRollback?.Invoke() ?? ValueTask.CompletedTask;
            }

            public ValueTask DisposeAsync()
            {
                Interlocked.Increment(ref owner.DisposedPreparations);
                return owner.OnCleanup?.Invoke() ?? ValueTask.CompletedTask;
            }
        }
    }
}
