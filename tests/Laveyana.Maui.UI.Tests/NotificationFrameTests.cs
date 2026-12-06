using Laveyana.Maui.UI.Notifications;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class NotificationFrameTests
{
    [Test]
    public void ExternalClockAdvancesMotionsAndSignalsWhenItCanStop()
    {
        int changes = 0, finished = 0;
        double latest = -1;
        var grid = new Grid();
        using var host = new UiNotificationHost(grid, null, null, () => changes++);
        host.AnimateMotion(grid, "test", 100, Easing.Linear, value => latest = value, () => finished++);
        Assert.That(host.NeedsDisplayFrames, Is.True);
        host.AdvanceDisplayFrame(1);
        host.AdvanceDisplayFrame(1.05);
        Assert.That(latest, Is.EqualTo(.5).Within(.0001));
        host.AdvanceDisplayFrame(1.2);
        Assert.That(latest, Is.EqualTo(1));
        Assert.That(finished, Is.EqualTo(1));
        Assert.That(changes, Is.EqualTo(2));
        Assert.That(host.NeedsDisplayFrames, Is.False);
    }

    [Test]
    public void PausingFinishesActiveMotionsAndDoesNotRunAbortedCallbacks()
    {
        var grid = new Grid();
        int finished = 0;
        using var host = new UiNotificationHost(grid, null, null, () => { });
        host.AnimateMotion(grid, "cancelled", 100, Easing.Linear, _ => { }, () => Assert.Fail("Aborted motion finished."));
        host.AbortMotion(grid, "cancelled");
        host.AnimateMotion(grid, "running", 100, Easing.Linear, _ => { }, () => finished++);
        host.PauseDisplayFrames(true);
        Assert.That(finished, Is.EqualTo(1));
        Assert.That(host.NeedsDisplayFrames, Is.False);
        host.PauseDisplayFrames(false);
        Assert.That(host.NeedsDisplayFrames, Is.False);
    }

    [Test]
    public void ReducedMotionFinishesCurrentAndFutureNotificationTransitionsWithoutFrames()
    {
        var grid = new Grid();
        using var host = new UiNotificationHost(grid, null, null, () => { });
        int finished = 0;
        host.AnimateMotion(grid, "expand", 100, Easing.Linear, _ => { }, () => finished++);
        host.SetReducedMotion(true);
        host.AnimateMotion(grid, "dismiss", 100, Easing.Linear, _ => { }, () => finished++);
        Assert.That(finished, Is.EqualTo(2));
        Assert.That(host.NeedsDisplayFrames, Is.False);
    }
}
