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
        int called = 0, removedCalls = 0;
        first = scheduler.Subscribe(_ =>
        {
            first!.Dispose();
            second!.Dispose();
            replacement = scheduler.Subscribe(_ => called++);
        });
        second = scheduler.Subscribe(_ => removedCalls++);
        source.Tick(1);
        Assert.That(called, Is.Zero);
        Assert.That(removedCalls, Is.Zero);
        Assert.That(scheduler.FailedCallbacks, Is.Zero);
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
        int removedCalls = 0;
        using var first = scheduler.Subscribe(_ => scheduler.Dispose());
        using var second = scheduler.Subscribe(_ => removedCalls++);
        source.Tick(1);
        source.Tick(2);
        Assert.That(removedCalls, Is.Zero);
        Assert.That(scheduler.FailedCallbacks, Is.Zero);
        Assert.That(source.Stopped, Is.EqualTo(1));
        Assert.Throws<ObjectDisposedException>(() => scheduler.Subscribe(_ => { }));
    }

    [Test]
    public void ThrowingSubscriberIsDisabledAndOtherSubscribersContinueOnTheSameSource()
    {
        var source = new Source();
        using var scheduler = new UiFrameScheduler(source.Start);
        int failed = 0, healthy = 0;
        using var broken = scheduler.Subscribe(_ => { failed++; throw new InvalidOperationException("draw failed"); });
        using var good = scheduler.Subscribe(_ => healthy++);
        Assert.DoesNotThrow(() => source.Tick(1));
        source.Tick(2);
        Assert.That(failed, Is.EqualTo(1));
        Assert.That(healthy, Is.EqualTo(2));
        Assert.That(scheduler.FailedCallbacks, Is.EqualTo(1));
        Assert.That(scheduler.GetUsage().SubscriberCallbacks, Is.EqualTo(3));
        Assert.That(scheduler.LastError?.Code, Is.EqualTo("render.callback"));
        Assert.That((source.Started, source.Stopped), Is.EqualTo((1, 0)));
        good.Dispose();
        Assert.That(source.Stopped, Is.EqualTo(1));
    }

    [Test]
    public void SynchronousFirstTickFailureStopsSourceAndInvalidatesStaleCallbacks()
    {
        Action<double>? stale = null;
        int stops = 0, calls = 0;
        using var scheduler = new UiFrameScheduler(tick =>
        {
            stale = tick;
            tick(1);
            return new Release(() => stops++);
        });
        using var broken = scheduler.Subscribe(_ => throw new InvalidOperationException("initial draw failed"));
        Assert.That(stops, Is.EqualTo(1));
        Assert.That(scheduler.FailedCallbacks, Is.EqualTo(1));
        var old = stale;
        using var next = scheduler.Subscribe(_ => calls++);
        old!(2);
        Assert.That(calls, Is.EqualTo(1));
        stale!(2);
        Assert.That(calls, Is.EqualTo(2));
        next.Dispose();
        Assert.That(stops, Is.EqualTo(2));
    }

    [Test]
    public void ThrowingSourceStopIsReportedAndOldGenerationCannotDeliverAfterRestart()
    {
        Action<double>? tick = null;
        int calls = 0;
        using var scheduler = new UiFrameScheduler(callback =>
        {
            tick = callback;
            return new Release(() => throw new InvalidOperationException("stop failed"));
        });
        var first = scheduler.Subscribe(_ => calls++);
        var stale = tick;
        Assert.DoesNotThrow(first.Dispose);
        Assert.That(scheduler.SourceFailures, Is.EqualTo(1));
        Assert.That(scheduler.LastError?.Code, Is.EqualTo("render.source.stop"));
        using var second = scheduler.Subscribe(_ => calls++);
        stale!(1);
        Assert.That(calls, Is.Zero);
        tick!(1);
        Assert.That(calls, Is.EqualTo(1));
        Assert.DoesNotThrow(scheduler.Dispose);
        Assert.That(scheduler.SourceFailures, Is.EqualTo(2));
    }

    [Test]
    public void SourceStartupFailureLeavesSchedulerAvailableAndInvalidatesItsOldCallback()
    {
        Action<double>? tick = null;
        bool fail = true;
        int calls = 0;
        using var scheduler = new UiFrameScheduler(callback =>
        {
            tick = callback;
            if (fail) throw new InvalidOperationException("start failed");
            return new Release(() => { });
        });
        Assert.Throws<InvalidOperationException>(() => scheduler.Subscribe(_ => calls++));
        Assert.That(scheduler.SourceFailures, Is.EqualTo(1));
        Assert.That(scheduler.LastError?.Code, Is.EqualTo("render.source.start"));
        var stale = tick;
        fail = false;
        using var renewed = scheduler.Subscribe(_ => calls++);
        stale!(1);
        tick!(1);
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test, Category("Stress")]
    public void LongSyntheticFrameRunPreservesCadenceAndReleasesEverySourceGeneration()
    {
        const int cycles = 20, frames = 6000;
        var source = new Source();
        using var scheduler = new UiFrameScheduler(source.Start);
        int fast = 0, slow = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long allocated = 0;
        for (int cycle = 0; cycle < cycles; cycle++)
        {
            var stale = source.Callback;
            using var a = scheduler.Subscribe(_ => fast++);
            using var b = scheduler.Subscribe(_ => slow++, 30);
            stale?.Invoke(cycle * 100 + 1);
            Assert.That(fast, Is.EqualTo(cycle * frames));
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < frames; frame++)
                source.Tick(cycle * 100 + frame / 120d);
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(fast, Is.EqualTo((cycle + 1) * frames));
            Assert.That(slow, Is.EqualTo((cycle + 1) * (frames / 4)));
        }
        Assert.That((source.Started, source.Stopped), Is.EqualTo((cycles, cycles)));
        Assert.That(scheduler.GetUsage().SourceTicks, Is.EqualTo((long)cycles * frames));
        Assert.That(scheduler.FailedCallbacks, Is.Zero);
        Assert.That(scheduler.SourceFailures, Is.Zero);
        TestContext.WriteLine($"Synthetic display: {cycles * frames} ticks, {fast + slow} deliveries, {allocated / (double)(cycles * frames):F2} B/tick; {clock.Elapsed.TotalMilliseconds:F1} ms");
    }

    private sealed class Release(Action stop) : IDisposable
    {
        public void Dispose() => stop();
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
