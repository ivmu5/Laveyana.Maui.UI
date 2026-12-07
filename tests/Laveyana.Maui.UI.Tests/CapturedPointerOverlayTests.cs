using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Overlays;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

public sealed class CapturedPointerOverlayTests
{
    [Test]
    public async Task GestureOverlayKeepsSourceEnabledAndConsumesNavigation()
    {
        var root = new Grid();
        var source = new Button();
        root.Children.Add(source);
        var router = new UiInputRouter(new InlineOwner());
        bool isolated = false;
        var host = new UiOverlayHost(root, new InlineOwner(), router, modal => isolated = modal, _ => false, (_, _) => { });
        try
        {
            var session = host.Show(new Grid(), new() { PointerCaptureOwner = source });
            Assert.That(source.IsEnabled, Is.True);
            Assert.That(isolated, Is.False);
            Assert.That(host.ModalLayer.Children, Is.Empty);
            Assert.That(host.OverlayLayer.Children.OfType<Grid>().Single().InputTransparent, Is.True);
            Assert.That(host.OverlayLayer.Children.OfType<BoxView>().Single().InputTransparent, Is.False);
            Assert.Throws<InvalidOperationException>(() => host.Show(new Grid()));
            Assert.That((await router.RouteAsync(new(UiInputAction.Forward))).Status, Is.EqualTo(UiInputStatus.Cancelled));
            Assert.That(session.Completion.IsCompleted, Is.False);
            Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Handled));
            Assert.That(await session.Completion.WaitAsync(TimeSpan.FromSeconds(2)), Is.EqualTo(UiOverlayCloseReason.Back));
            Assert.That(host.OpenCount, Is.Zero);
            Assert.That(source.IsEnabled, Is.True);
            Assert.That(host.OverlayLayer.Children, Is.Empty);
        }
        finally { host.Dispose(); }
    }

    [Test]
    public async Task DetachmentOrHigherModalInvalidatesGestureSession()
    {
        var root = new Grid();
        var source = new Button();
        root.Children.Add(source);
        var owner = new InlineOwner();
        var host = new UiOverlayHost(root, owner, new UiInputRouter(owner), _ => { }, _ => false, (_, _) => { });
        try
        {
            var first = host.Show(new Grid(), new() { PointerCaptureOwner = source });
            source.IsEnabled = false;
            Assert.That(await first.Completion.WaitAsync(TimeSpan.FromSeconds(2)), Is.EqualTo(UiOverlayCloseReason.AnchorUnavailable));
            source.IsEnabled = true;
            var second = host.Show(new Grid(), new() { PointerCaptureOwner = source });
            host.OverlayLayer.IsEnabled = false;
            Assert.That(await second.Completion.WaitAsync(TimeSpan.FromSeconds(2)), Is.EqualTo(UiOverlayCloseReason.AnchorUnavailable));
            host.OverlayLayer.IsEnabled = true;
            var third = host.Show(new Grid(), new() { PointerCaptureOwner = source });
            root.Children.Remove(source);
            Assert.That(await third.Completion.WaitAsync(TimeSpan.FromSeconds(2)), Is.EqualTo(UiOverlayCloseReason.AnchorUnavailable));
            Assert.That(host.OpenCount, Is.Zero);
        }
        finally { host.Dispose(); }
    }

    [Test]
    public void RejectsMixedModesAndUnavailableSourceBeforeAttachment()
    {
        var root = new Grid();
        var source = new Button();
        root.Children.Add(source);
        var owner = new InlineOwner();
        var host = new UiOverlayHost(root, owner, new UiInputRouter(owner), _ => { }, _ => false, (_, _) => { });
        try
        {
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { PointerCaptureOwner = new Button() }));
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { PointerCaptureOwner = source, IsModal = true }));
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { PointerCaptureOwner = source, Anchor = source }));
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { PointerCaptureOwner = source, Placement = UiOverlayPlacementMode.BottomSheet }));
            Assert.That(host.OpenCount, Is.Zero);
            var modal = host.Show(new Grid(), new() { IsModal = true });
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { PointerCaptureOwner = source }));
            modal.Close();
        }
        finally { host.Dispose(); }
    }

    private sealed class InlineOwner : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }
}
