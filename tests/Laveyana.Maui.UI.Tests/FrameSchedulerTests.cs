using Laveyana.Maui.UI.Animation;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class FrameSchedulerTests
{
    [Test]
    public void UpdatesAtIndependentRatesOnOneSource()
    {
        var source = new Source();
        using var scheduler = new UiFrameScheduler(source.Start);
        int[] counts = new int[4];
        int[] rates = [30, 60, 90, 120];
        var subscriptions = new IDisposable[4];
        for (int i = 0; i < rates.Length; i++)
        {
            int index = i;
            subscriptions[i] = scheduler.Subscribe(_ => counts[index]++, rates[index]);
        }
        for (int i = 0; i < 1200; i++) source.Tick(10 + i / 120d);
        for (int i = 0; i < rates.Length; i++)
        {
            Assert.That(counts[i], Is.InRange(rates[i] * 10 - 1, rates[i] * 10 + 1));
            subscriptions[i].Dispose();
        }
        Assert.That((source.Started, source.Stopped), Is.EqualTo((1, 1)));
    }

    [Test]
    public void RemovesAndAddsSubscriptionsDuringTick()
    {
        var source = new Source();
        using var scheduler = new UiFrameScheduler(source.Start);
        IDisposable? first = null, second = null, replacement = null;
        int called = 0;
        first = scheduler.Subscribe(_ =>
        {
            first!.Dispose();
            second!.Dispose();
            replacement = scheduler.Subscribe(_ => called++);
        });
        second = scheduler.Subscribe(_ => Assert.Fail("Removed listener ran."));
        source.Tick(1);
        Assert.That(called, Is.Zero);
        source.Tick(1.01);
        Assert.That(called, Is.EqualTo(1));
        Assert.That((source.Started, source.Stopped), Is.EqualTo((1, 0)));
        replacement!.Dispose();
        Assert.That(source.Stopped, Is.EqualTo(1));

        var stale = source.Callback;
        using var renewed = scheduler.Subscribe(_ => called++);
        stale!(2);
        Assert.That(called, Is.EqualTo(1));
        source.Tick(2);
        Assert.That(called, Is.EqualTo(2));
    }

    [Test]
    public void DisposesFromItsSubscriberWithoutCallingLaterListeners()
    {
        var source = new Source();
        using var scheduler = new UiFrameScheduler(source.Start);
        using var first = scheduler.Subscribe(_ => scheduler.Dispose());
        using var second = scheduler.Subscribe(_ => Assert.Fail("Disposed listener ran."));
        source.Tick(1);
        source.Tick(2);
        Assert.That(source.Stopped, Is.EqualTo(1));
        Assert.Throws<ObjectDisposedException>(() => scheduler.Subscribe(_ => { }));
    }

    private sealed class Source : IDisposable
    {
        public int Started, Stopped;
        public Action<double>? Callback;
        public IDisposable Start(Action<double> tick)
        {
            Started++;
            Callback = tick;
            return this;
        }
        public void Tick(double seconds) => Callback!(seconds);
        public void Dispose() => Stopped++;
    }
}
