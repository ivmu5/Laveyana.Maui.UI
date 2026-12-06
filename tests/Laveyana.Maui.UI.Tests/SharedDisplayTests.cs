using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Layout;
using Laveyana.Maui.UI.Themes;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class SharedDisplayTests
{
    [Test]
    public void LeavingAutomaticModeAcceptsTheFirstFrameAndStartsANewCadence()
    {
        UiDisplayFrameClock clock = default;
        Assert.That(clock.TryAdvance(1, 30, out _), Is.True);
        Assert.That(clock.TryAdvance(1.001, 0, out _), Is.True);
        Assert.That(clock.TryAdvance(1.002, 0, out _), Is.True);
        Assert.That(clock.TryAdvance(1.003, 30, out _), Is.True);
        Assert.That(clock.TryAdvance(1.02, 30, out _), Is.False);
        Assert.That(clock.TryAdvance(1.04, 30, out _), Is.True);
    }

    [Test]
    public void DisplayClockSkipsInvalidAndExcessFrames()
    {
        UiDisplayFrameClock clock = default;
        Assert.That(clock.TryAdvance(100, 60, out var elapsed), Is.True);
        Assert.That(elapsed, Is.EqualTo(1f / 60));
        Assert.That(clock.TryAdvance(100 + 1d / 120, 60, out _), Is.False);
        Assert.That(clock.TryAdvance(double.NaN, 60, out _), Is.False);
        Assert.That(clock.TryAdvance(100.5, 60, out elapsed), Is.True);
        Assert.That(elapsed, Is.EqualTo(.1f));
    }

    [Test]
    public void SharedGeometryHandlesClippingAndAncestorOrder()
    {
        Assert.That(UiPopupPlacement.AtPoint(156, 156, 160, 160, 60, 60, 8, 4), Is.EqualTo((92d, 92d)));
        Assert.That(UiSwipeMath.Offsets(100, 30, true), Is.EqualTo((-70d, 35d, 30d)));
        Assert.That(UiSwipeMath.Classify(11, 9, 8), Is.EqualTo(UiTouchAxis.Vertical));
        Assert.That(UiVirtualListMath.ItemOffset(4, 55, 50, 140, 400, center: true), Is.EqualTo(175));
        Span<int> parents = stackalloc int[2];
        int count = UiTreeListMath.PinnedParents(UiTreeListMath.ParentIndexes([0, 1, 2, 3, 0]), 3, parents);
        Assert.That(parents[..count].ToArray(), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(UiTreeListMath.PinnedParents([2, 0, 1], 2, parents), Is.EqualTo(2));
    }

    [Test]
    public void SharedMotionAndColorsHaveStableEndpoints()
    {
        Assert.That(UiMarquee.Offset(18, 2.2, 18, 1.2), Is.EqualTo(18).Within(.0001));
        Assert.That(UiContrast.Ratio(1, 0), Is.EqualTo(21).Within(.0001));
        var wide = UiRailLayout.Measure(1200, 700, 16, 12, 660, 180, 240, 420, 116, 320);
        Assert.That(wide, Is.EqualTo(new UiRailLayout(1164, 240)));
    }
}
