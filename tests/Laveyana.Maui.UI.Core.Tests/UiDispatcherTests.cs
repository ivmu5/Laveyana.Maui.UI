using System.Collections.Concurrent;
using Laveyana.Maui.UI.Core;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class UiDispatcherTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task RunsImmediatelyOnTheOwningContext()
    {
        var dispatcher = new ManualDispatcher { IsDispatchRequired = false };
        int calls = 0;

        await dispatcher.InvokeAsync(() => calls++);

        Assert.That(calls, Is.EqualTo(1));
        Assert.That(dispatcher.PendingCount, Is.Zero);
    }

    [Test]
    public async Task WaitsForTheOwningContextToRunTheCallback()
    {
        var dispatcher = new ManualDispatcher();
        int calls = 0;

        Task work = dispatcher.InvokeAsync(() => calls++).AsTask();
        Assert.That(work.IsCompleted, Is.False);
        Assert.That(dispatcher.PendingCount, Is.EqualTo(1));

        dispatcher.RunNext();
        await work.WaitAsync(Timeout);
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void ACancelledCallerLeavesTheQueueEmpty()
    {
        var dispatcher = new ManualDispatcher();
        var token = new CancellationToken(canceled: true);

        var failure = Assert.CatchAsync<OperationCanceledException>(async () =>
            await dispatcher.InvokeAsync(() => Assert.Fail("Cancelled work ran."), token));

        Assert.That(failure!.CancellationToken, Is.EqualTo(token));
        Assert.That(dispatcher.PendingCount, Is.Zero);
    }

    [Test]
    public void RejectedWorkCompletesWithAnError()
    {
        var dispatcher = new ManualDispatcher { AcceptsWork = false };

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await dispatcher.InvokeAsync(() => Assert.Fail("Rejected work ran.")).AsTask().WaitAsync(Timeout));

        Assert.That(dispatcher.PendingCount, Is.Zero);
    }

    [Test]
    public void ReportsAnExceptionFromTheScheduler()
    {
        var expected = new InvalidOperationException("Scheduler failed.");
        var dispatcher = new ManualDispatcher { DispatchFailure = expected };

        var failure = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await dispatcher.InvokeAsync(() => Assert.Fail("Rejected work ran.")).AsTask().WaitAsync(Timeout));

        Assert.That(failure, Is.SameAs(expected));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReportsAnExceptionFromTheCallback(bool dispatchRequired)
    {
        var dispatcher = new ManualDispatcher { IsDispatchRequired = dispatchRequired };
        var expected = new InvalidOperationException("Callback failed.");

        Task work = dispatcher.InvokeAsync(() => throw expected).AsTask();
        if (dispatchRequired) dispatcher.RunNext();

        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () => await work.WaitAsync(Timeout)), Is.SameAs(expected));
    }

    [Test]
    public async Task ClosingTheWindowCancelsItsQueuedWork()
    {
        await using var host = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var app = host.GetRequiredService<UiScopeFactory>().CreateApplication();
        var window = app.CreateChild(UiScopeKind.Window);
        var dispatcher = new ManualDispatcher();
        int calls = 0;
        Task work = dispatcher.InvokeAsync(() => calls++, window.Stopping).AsTask();

        await window.DisposeAsync();
        var failure = Assert.CatchAsync<OperationCanceledException>(async () => await work.WaitAsync(Timeout));

        Assert.That(failure!.CancellationToken, Is.EqualTo(window.Stopping));
        dispatcher.RunNext();
        Assert.That(calls, Is.Zero);
    }

    [Test]
    public async Task ACallbackThatHasStartedCompletesDespiteCancellation()
    {
        var dispatcher = new ManualDispatcher();
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        Task work = dispatcher.InvokeAsync(() =>
        {
            entered.SetResult();
            if (!release.Wait(Timeout)) throw new TimeoutException("The test did not release the callback.");
        }, cancellation.Token).AsTask();

        Task scheduled = Task.Run(dispatcher.RunNext);
        try
        {
            await entered.Task.WaitAsync(Timeout);
            cancellation.Cancel();
            Assert.That(work.IsCompleted, Is.False);
        }
        finally
        {
            release.Set();
        }

        await Task.WhenAll(work, scheduled).WaitAsync(Timeout);
    }

    private sealed class ManualDispatcher : IUiDispatcher
    {
        private readonly ConcurrentQueue<Action> _callbacks = new();

        public bool IsDispatchRequired { get; init; } = true;
        public bool AcceptsWork { get; init; } = true;
        public Exception? DispatchFailure { get; init; }
        public int PendingCount => _callbacks.Count;

        public bool TryDispatch(Action callback)
        {
            if (DispatchFailure is { } failure) throw failure;
            if (!AcceptsWork) return false;
            _callbacks.Enqueue(callback);
            return true;
        }

        public void RunNext()
        {
            if (!_callbacks.TryDequeue(out var callback)) throw new InvalidOperationException("The queue is empty.");
            callback();
        }
    }
}
