using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Overlays;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

public sealed class AdaptiveOverlayTests
{
    [Test]
    public void AdaptiveSheetFillsPortraitAndRetainsAnchorsInLandscape()
    {
        var options = new UiOverlayOptions { Placement = UiOverlayPlacementMode.AdaptiveBottomSheet };
        Assert.That(UiOverlayPlacement.UseBottomSheet(new Size(400, 800), options), Is.True);
        Assert.That(UiOverlayPlacement.UseBottomSheet(new Size(800, 400), options), Is.False);
        Assert.That(UiOverlayPlacement.UseBottomSheet(new Size(836, 1000), options), Is.False);
        Assert.That(UiOverlayPlacement.UseBottomSheet(new Size(400, 400), options), Is.False);
        Assert.That(UiOverlayPlacement.PlaceBottomSheet(new Size(400, 800), new Size(350, 900), 36),
            Is.EqualTo(new Rect(0, 36, 400, 764)));
        Assert.That(UiOverlayPlacement.PlaceBottomSheet(new Size(400, 800), new Size(350, 200), 36),
            Is.EqualTo(new Rect(0, 600, 400, 200)));
        Assert.That(UiOverlayPlacement.PlaceBottomSheet(new Size(12, 10), new Size(100, 100), 36),
            Is.EqualTo(new Rect(0, 5, 12, 5)));
    }

    [Test]
    public async Task ModalBackUsesOnlyItsActiveScopeAndNeverFallsThrough()
    {
        var owner = new InlineOwner();
        var router = new UiInputRouter(owner);
        var key = new UiPageKey<long>("overlay-test");
        var root = new UiNavigationScope(new Presenter(), new() { StartPage = key.At(0L) });
        await using var service = new UiNavigationService(router, root);
        await root.StartAsync();
        await root.NavigateAsync(key.At(1L));
        var rootBefore = root.Snapshot;
        bool selected = true;
        var presenter = new Presenter();
        var child = service.CreateScope(new UiKey<UiNavigationScope>("overlay-child"),
            presenter, () => selected, new() { StartPage = key.At(0L) });
        await child.StartAsync();
        await child.NavigateAsync(key.At(1L));
        var host = new UiOverlayHost(new Grid(), owner, router, _ => { }, _ => false, (_, _) => { });
        try
        {
            var modal = host.Show(new Grid(), new() { IsModal = true, BackNavigationScope = child });
            presenter.OnBackCommit = () => modal.Close();
            var childBefore = child.Snapshot;
            presenter.AllowBack = false;
            Assert.That((await service.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.Rejected));
            Assert.That(modal.Completion.IsCompleted, Is.False);
            Assert.That(child.Snapshot, Is.SameAs(childBefore));
            Assert.That(root.Snapshot, Is.SameAs(rootBefore));

            presenter.AllowBack = true;
            var nested = host.Show(new Grid(), new() { IsModal = true });
            Assert.That((await service.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.Applied));
            Assert.That(await nested.Completion, Is.EqualTo(UiOverlayCloseReason.Back));
            Assert.That(modal.Completion.IsCompleted, Is.False);
            Assert.That(child.Snapshot, Is.SameAs(childBefore));

            selected = false;
            Assert.That((await service.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
            Assert.That(modal.Completion.IsCompleted, Is.False);
            Assert.That(root.Snapshot, Is.SameAs(rootBefore));
            selected = true;
            Assert.That((await child.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.Applied));
            Assert.That(await modal.Completion, Is.EqualTo(UiOverlayCloseReason.Programmatic));
            Assert.That(child.Snapshot.Current!.Page.Get(key), Is.Zero);
            Assert.That(root.Snapshot, Is.SameAs(rootBefore));

            var exhausted = host.Show(new Grid(), new() { IsModal = true, BackNavigationScope = child });
            Assert.That((await service.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.Rejected));
            Assert.That(exhausted.Completion.IsCompleted, Is.False);
            Assert.That(root.Snapshot, Is.SameAs(rootBefore));
            exhausted.Close();
        }
        finally { host.Dispose(); }
    }

    [Test]
    public async Task RejectsForeignScopeAndUncoordinatedDismissalOptions()
    {
        var owner = new InlineOwner();
        var router = new UiInputRouter(owner);
        var root = new UiNavigationScope(new Presenter());
        await using var service = new UiNavigationService(router, root);
        await using var foreign = new UiNavigationScope(new Presenter());
        var host = new UiOverlayHost(new Grid(), owner, router, _ => { }, _ => false, (_, _) => { });
        try
        {
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { IsModal = true, BackNavigationScope = foreign }));
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { BackNavigationScope = root }));
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { IsModal = true, BackNavigationScope = root, DismissOnOutsideTap = true }));
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { Placement = UiOverlayPlacementMode.BottomSheet, BottomSheetTopInset = double.NaN }));
            Assert.That(host.OpenCount, Is.Zero);
        }
        finally { host.Dispose(); }
    }

    private sealed class InlineOwner : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }

    private sealed class Presenter : IUiNavigationPresenter
    {
        internal bool AllowBack = true;
        internal Action? OnBackCommit;

        public ValueTask<bool> CanLeaveAsync(UiNavigationPresentation transition, CancellationToken token) =>
            ValueTask.FromResult(transition.Action != UiNavigationAction.Back || AllowBack);

        public ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation transition, CancellationToken token) =>
            ValueTask.FromResult<IUiNavigationActivation>(new Activation(
                transition.Action == UiNavigationAction.Back ? OnBackCommit : null));
    }

    private sealed class Activation(Action? commit) : IUiNavigationActivation
    {
        private bool _applied;
        public ValueTask ApplyAsync(CancellationToken token) { _applied = true; return ValueTask.CompletedTask; }
        public ValueTask RollbackAsync() { _applied = false; return ValueTask.CompletedTask; }
        public ValueTask DisposeAsync()
        {
            if (_applied) commit?.Invoke();
            _applied = false;
            return ValueTask.CompletedTask;
        }
    }
}
