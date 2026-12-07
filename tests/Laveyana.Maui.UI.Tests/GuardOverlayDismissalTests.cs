using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Overlays;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

public sealed class GuardOverlayDismissalTests
{
    [TestCase(UiInputAction.Back, UiInputSource.Keyboard)]
    [TestCase(UiInputAction.Cancel, UiInputSource.Mouse)]
    [TestCase(UiInputAction.Back, UiInputSource.SystemBack)]
    public async Task RepeatedUserBackCancelsExactConfirmationWithoutQueuingNavigation(
        UiInputAction action, UiInputSource source)
    {
        var owner = new InlineOwner();
        var router = new UiInputRouter(owner);
        var host = new UiOverlayHost(new Grid(), owner, router, _ => { }, _ => false, (_, _) => { });
        var presenter = new Presenter(host);
        var key = new UiPageKey<long>("guard-editor");
        var root = new UiNavigationScope(presenter, new() { StartPage = key.At(0L) });
        await using var service = new UiNavigationService(router, root);
        using var lifetime = new CancellationTokenSource();
        var timeout = TimeSpan.FromSeconds(3);
        try
        {
            await root.StartAsync();
            await root.NavigateAsync(key.At(1L));
            var before = root.Snapshot;
            var departure = service.BackAsync(lifetime.Token);
            var modal = await presenter.Opened.Task.WaitAsync(timeout);
            Assert.That(service.OutstandingCount, Is.EqualTo(1));
            // An unrelated nested surface is not the registered confirmation.
            var covering = host.Show(new Grid(), new() { IsModal = true });
            Assert.That((await router.RouteAsync(new(action, source)).AsTask().WaitAsync(timeout)).Status,
                Is.EqualTo(UiInputStatus.Cancelled));
            Assert.That(covering.Completion.IsCompleted, Is.False);
            Assert.That(modal.Completion.IsCompleted, Is.False);
            covering.Close();

            Assert.That((await router.RouteAsync(new(action, source)).AsTask().WaitAsync(timeout)).Status,
                Is.EqualTo(UiInputStatus.Handled));
            Assert.That(await modal.Completion, Is.EqualTo(UiOverlayCloseReason.Back));
            Assert.That(modal.CloseError, Is.Null);
            Assert.That(departure.IsCompleted, Is.False);
            Assert.That(service.OutstandingCount, Is.EqualTo(1));
            // A late second Back must not dismiss a new overlay or queue a pop.
            var newer = host.Show(new Grid(), new() { IsModal = true });
            Assert.That((await router.RouteAsync(new(action, source)).AsTask().WaitAsync(timeout)).Status,
                Is.EqualTo(UiInputStatus.Cancelled));
            Assert.That(newer.Completion.IsCompleted, Is.False);
            newer.Close();
            presenter.Finish.TrySetResult();
            Assert.That((await departure.WaitAsync(timeout)).Status, Is.EqualTo(UiNavigationStatus.Rejected));
            Assert.That(root.Snapshot, Is.SameAs(before));
            Assert.That(service.OutstandingCount, Is.Zero);
            Assert.That(presenter.GuardCalls, Is.EqualTo(1));
            // After completion, ordinary input routing is restored.
            var normal = host.Show(new Grid(), new() { IsModal = true });
            Assert.That((await router.RouteAsync(new(action, source)).AsTask().WaitAsync(timeout)).Status,
                Is.EqualTo(UiInputStatus.Handled));
            Assert.That(await normal.Completion, Is.EqualTo(UiOverlayCloseReason.Back));
            Assert.That(root.Snapshot, Is.SameAs(before));
        }
        finally
        {
            lifetime.Cancel();
            presenter.Finish.TrySetResult();
            host.Dispose();
        }
    }

    [Test]
    public void RejectsOptInForNonModalOrNonDismissibleOverlay()
    {
        var owner = new InlineOwner();
        var host = new UiOverlayHost(new Grid(), owner, new UiInputRouter(owner), _ => { }, _ => false, (_, _) => { });
        try
        {
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { DismissWhileNavigationPending = true }));
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new()
            {
                IsModal = true, DismissOnBack = false, DismissWhileNavigationPending = true
            }));
            Assert.That(host.OpenCount, Is.Zero);
        }
        finally { host.Dispose(); }
    }

    private sealed class InlineOwner : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }

    private sealed class Presenter(UiOverlayHost host) : IUiNavigationPresenter
    {
        internal readonly TaskCompletionSource<UiOverlaySession> Opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int GuardCalls;

        public async ValueTask<bool> CanLeaveAsync(UiNavigationPresentation transition, CancellationToken token)
        {
            if (transition.Action != UiNavigationAction.Back) return true;
            GuardCalls++;
            var modal = host.Show(new Grid(), new() { IsModal = true, DismissWhileNavigationPending = true });
            Opened.TrySetResult(modal);
            var reason = await modal.Completion.WaitAsync(token).ConfigureAwait(false);
            await Finish.Task.WaitAsync(token).ConfigureAwait(false);
            return reason == UiOverlayCloseReason.Programmatic;
        }

        public ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation transition, CancellationToken token) =>
            ValueTask.FromResult<IUiNavigationActivation>(new Activation());
    }

    private sealed class Activation : IUiNavigationActivation
    {
        public ValueTask ApplyAsync(CancellationToken token) => ValueTask.CompletedTask;
        public ValueTask RollbackAsync() => ValueTask.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
