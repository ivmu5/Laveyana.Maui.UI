using Laveyana.Maui.UI.Overlays;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

public sealed class OverlayPointPlacementTests
{
    [Test]
    public void PrefersBelowRightAndFlipsBothAxesAtEdges()
    {
        Assert.That(UiOverlayPlacement.PlaceAtPoint(new Size(400, 300), new Size(100, 80), new Point(50, 60)),
            Is.EqualTo(new Rect(54, 64, 100, 80)));
        Assert.That(UiOverlayPlacement.PlaceAtPoint(new Size(400, 300), new Size(100, 80), new Point(390, 290)),
            Is.EqualTo(new Rect(286, 206, 100, 80)));
    }

    [Test]
    public void ResizingClampsPointAndOversizedContent()
    {
        var result = UiOverlayPlacement.PlaceAtPoint(new Size(140, 90), new Size(500, 300), new Point(900, -50));
        Assert.That(result, Is.EqualTo(new Rect(8, 8, 124, 74)));
    }

    [Test]
    public void TinyViewportDoesNotIntroduceAnOutOfBoundsMargin()
    {
        Assert.That(UiOverlayPlacement.PlaceAtPoint(new Size(10, 100), new Size(200, 200), new Point(8, 80)),
            Is.EqualTo(new Rect(0, 8, 10, 84)));
    }

    [Test]
    public void ExistingCenteredAndElementPlacementAreUnchanged()
    {
        Assert.That(UiOverlayPlacement.Place(new Size(400, 300), new Size(100, 80), null),
            Is.EqualTo(new Rect(150, 110, 100, 80)));
        Assert.That(UiOverlayPlacement.Place(new Size(400, 300), new Size(100, 80), new Rect(50, 60, 40, 20)),
            Is.EqualTo(new Rect(50, 88, 100, 80)));
    }

    [Test]
    public void InvalidPointOrConflictingAnchorsDoNotAttachAnOverlay()
    {
        var root = new Grid();
        var owner = new InlineOwner();
        var host = new UiOverlayHost(root, owner, new UiInputRouter(owner), _ => { }, _ => false, (_, _) => { });
        try
        {
            var content = new Grid();
            Assert.Throws<ArgumentException>(() => host.Show(content, new() { AnchorPoint = new Point(double.NaN, 0) }));
            Assert.Throws<ArgumentException>(() => host.Show(content, new() { Anchor = root, AnchorPoint = new Point(1, 2) }));
            Assert.That(host.OpenCount, Is.Zero);
            Assert.That(content.Parent, Is.Null);
        }
        finally { host.Dispose(); }
    }

    [Test]
    public void LiveOpacityChangesOnlyTheFirstModalScrim()
    {
        var root = new Grid();
        var owner = new InlineOwner();
        var host = new UiOverlayHost(root, owner, new UiInputRouter(owner), _ => { }, _ => false, (_, _) => { });
        try
        {
            Assert.That(host.ModalBackdropOpacity, Is.EqualTo(.26));
            host.Show(new Grid(), new() { IsModal = true });
            host.Show(new Grid(), new() { IsModal = true });
            var blockers = host.ModalLayer.Children.OfType<BoxView>().ToArray();
            Assert.That(blockers.Length, Is.EqualTo(2));
            Assert.That(blockers[0].Color.Alpha, Is.EqualTo(.26).Within(.0001));
            Assert.That(blockers[1].Color.Alpha, Is.Zero);
            host.ModalBackdropOpacity = .12;
            Assert.That(blockers[0].Color.Alpha, Is.EqualTo(.12).Within(.0001));
            Assert.That(blockers[1].Color.Alpha, Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => host.ModalBackdropOpacity = double.PositiveInfinity);
            Assert.That(host.ModalBackdropOpacity, Is.EqualTo(.12));
            host.ModalBackdropOpacity = 0;
            Assert.That(blockers[0].Color.Alpha, Is.Zero);
            Assert.That(host.OpenCount, Is.EqualTo(2));
            Assert.That(blockers[1].InputTransparent, Is.False);
        }
        finally { host.Dispose(); }
    }

    private sealed class InlineOwner : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback)
        {
            callback();
            return true;
        }
    }
}
