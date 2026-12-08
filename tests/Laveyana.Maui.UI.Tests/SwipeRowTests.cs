using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Overlays;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class SwipeRowTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void RebindingInvalidatesTheOriginalGesture(bool moved)
    {
        var row = new UiSwipeRow(usePanGesture: false);
        int original = 0, replacement = 0;
        row.Bind(new Label(), () => new("Original", () => original++), null);
        ((IView)row).Arrange(new Rect(0, 0, 320, 60));
        row.Begin();
        Assert.That(row.IsTracking, Is.True);
        if (moved) row.Update(200, 0);

        row.Bind(new Label(), () => new("Replacement", () => replacement++), null);
        Assert.That(row.IsTracking, Is.False);
        row.Update(200, 0);
        row.Complete();
        Assert.That(original, Is.Zero);
        Assert.That(replacement, Is.Zero);

        row.Begin();
        row.Update(200, 0);
        row.Complete();
        row.Complete();
        Assert.That(replacement, Is.EqualTo(1));
    }

    [Test]
    public void DisabledRowDoesNotCommitAnAlreadyRecognizedGesture()
    {
        var row = new UiSwipeRow(usePanGesture: false);
        int invoked = 0;
        row.Bind(new Label(), () => new("Action", () => invoked++), null);
        ((IView)row).Arrange(new Rect(0, 0, 320, 60));
        row.Begin();
        row.Update(200, 0);
        row.IsEnabled = false;
        row.Complete();
        Assert.That(invoked, Is.Zero);
        Assert.That(row.IsTracking, Is.False);
    }

    [Test]
    public void ReenablingDoesNotRestoreTheCancelledGesture()
    {
        var row = new UiSwipeRow(usePanGesture: false);
        int invoked = 0, ended = 0;
        row.TrackingEnded += (_, _) => ended++;
        row.Bind(new Label(), () => new("Action", () => invoked++), null);
        ((IView)row).Arrange(new Rect(0, 0, 320, 60));
        row.Begin();
        row.Update(200, 0);

        row.IsEnabled = false;
        Assert.That(ended, Is.EqualTo(1));
        row.IsEnabled = true;
        row.Update(220, 0);
        row.Complete();
        Assert.That(invoked, Is.Zero);
        Assert.That(ended, Is.EqualTo(1));
    }

    [Test]
    public void ResizeCancelsTheGestureBeforeRelease()
    {
        var row = new UiSwipeRow(usePanGesture: false);
        row.Bind(new Label(), () => new("Action", () => Assert.Fail("Unexpected action")), null);
        ((IView)row).Arrange(new Rect(0, 0, 320, 60));
        row.Begin();
        row.Update(200, 0);

        ((IView)row).Arrange(new Rect(0, 0, 310, 60));
        Assert.That(row.IsTracking, Is.False);
        row.Complete();
    }

    [TestCase(2)]
    [TestCase(3)]
    public void RebindingWhileResolvingAnActionInvalidatesIt(int resolveAt)
    {
        var row = new UiSwipeRow(usePanGesture: false);
        var original = new UiOverlayAction("Original", () => Assert.Fail("Stale action executed"));
        var replacement = new UiOverlayAction("Replacement", () => Assert.Fail("Replacement action executed"));
        int resolves = 0;
        row.Bind(new Label(), () =>
        {
            if (++resolves == resolveAt) row.Bind(new Label(), () => replacement, null);
            return original;
        }, null);
        ((IView)row).Arrange(new Rect(0, 0, 320, 60));

        row.Begin();
        row.Update(200, 0);
        row.Complete();
        Assert.That(row.IsTracking, Is.False);
        Assert.That(resolves, Is.EqualTo(resolveAt));
    }

    [Test]
    public void UnbindingCancelsPendingGesture()
    {
        var row = new UiSwipeRow(usePanGesture: false);
        row.Bind(new Label(), () => new("Action", () => Assert.Fail("Unexpected action")), null);
        row.Begin();
        row.Unbind();
        Assert.That(row.IsTracking, Is.False);
        row.Complete();
    }
}
