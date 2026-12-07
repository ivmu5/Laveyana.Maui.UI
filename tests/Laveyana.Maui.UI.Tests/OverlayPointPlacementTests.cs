using Laveyana.Maui.UI.Overlays;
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
}
