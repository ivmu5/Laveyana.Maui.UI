using Laveyana.Maui.UI.Overlays;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class OverlayBackdropTests
{
    [Test]
    public void NestedOpenKeepsOneOpacityAndClosingReversesAnActiveFade()
    {
        var backdrop = new UiOverlayBackdrop();
        Assert.That(backdrop.InputTransparent, Is.True);
        backdrop.SetOpen(true);
        backdrop.Advance(1);
        backdrop.Advance(1.05);
        double half = backdrop.Opacity;
        Assert.That(half, Is.InRange(.001, .119));

        backdrop.SetOpen(true);
        backdrop.Advance(1.08);
        Assert.That(backdrop.Opacity, Is.GreaterThan(half).And.LessThanOrEqualTo(.12));
        backdrop.SetOpen(false);
        double reverseFrom = backdrop.Opacity;
        backdrop.Advance(1.09);
        Assert.That(backdrop.Opacity, Is.EqualTo(reverseFrom));

        backdrop.Advance(1.3);
        Assert.That(backdrop.Opacity, Is.Zero);
        Assert.That(backdrop.NeedsFrames, Is.False);
    }

    [Test]
    public void SuspendedFadeCanBeFinishedAtTheConfiguredOpacity()
    {
        var backdrop = new UiOverlayBackdrop { MaximumOpacity = .15 };
        backdrop.SetOpen(true);
        backdrop.Finish();
        Assert.That(backdrop.Opacity, Is.EqualTo(.15));
        Assert.That(backdrop.NeedsFrames, Is.False);
    }
}
