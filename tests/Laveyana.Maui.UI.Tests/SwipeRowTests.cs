using Laveyana.Maui.UI.Controls;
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
