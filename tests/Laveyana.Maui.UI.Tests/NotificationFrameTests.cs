using Laveyana.Maui.UI.Notifications;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class NotificationFrameTests
{
    [Test]
    public void ReentrantFrameDoesNotInterleaveWithTheCurrentMotionBatch()
    {
        var grid = new Grid();
        using var host = new UiNotificationHost(grid, null, null, () => { });
        bool entered = true;
        double other = -1;
        host.AnimateMotion(grid, "first", 1000, Easing.Linear, _ =>
        {
            if (entered) return;
            entered = true;
            host.AdvanceDisplayFrame(1.75);
        }, () => { });
        host.AnimateMotion(grid, "other", 1000, Easing.Linear, value => other = value, () => { });
        entered = false;

        host.AdvanceDisplayFrame(1);
        host.AdvanceDisplayFrame(1.5);

        Assert.That(other, Is.EqualTo(.5).Within(1e-8));
    }

    [Test]
    public void FailingMotionReleasesItsFrameDemandWithoutInterruptingOtherMotions()
    {
        var grid = new Grid();
        using var host = new UiNotificationHost(grid, null, null, () => { });
        int completed = 0, cleanedUp = 0;
        host.AnimateMotion(grid, "broken", 1000, Easing.Linear, value =>
        {
            if (value > 0) throw new InvalidOperationException("Presentation failed.");
        }, () => cleanedUp++);
        host.AnimateMotion(grid, "healthy", 1000, Easing.Linear, _ => { }, () => completed++);

        host.AdvanceDisplayFrame(1);
        host.AdvanceDisplayFrame(1.5);
        host.AdvanceDisplayFrame(2);

        Assert.That(host.LastError?.Code, Is.EqualTo("notification.motion"));
        Assert.That(cleanedUp, Is.EqualTo(1));
        Assert.That(completed, Is.EqualTo(1));
        Assert.That(host.NeedsDisplayFrames, Is.False);
    }

    [TestCase(30)]
    [TestCase(60)]
    [TestCase(90)]
    [TestCase(120)]
    [TestCase(144)]
    public void TimestampDrivenMotionHasTheSameDurationAcrossRefreshRates(int refreshRate)
    {
        var grid = new Grid();
        using var host = new UiNotificationHost(grid, null, null, () => { });
        int completed = 0;
        double progress = -1;
        host.AnimateMotion(grid, "timed", 1000, Easing.Linear, value => progress = value, () => completed++);

        for (int i = 0; i <= refreshRate; i++)
        {
            host.AdvanceDisplayFrame(1 + i / (double)refreshRate);
            if (i == refreshRate / 2) Assert.That(progress, Is.EqualTo(.5).Within(1e-8));
        }

        Assert.That(completed, Is.EqualTo(1));
        Assert.That(host.NeedsDisplayFrames, Is.False);
    }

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
