using Laveyana.Maui.UI.Core;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class CoreTests
{
    [Test]
    public void KeysUseTheirValueTypeAndOrdinalName()
    {
        var key = new UiKey<int>("tracks");
        var keys = new Dictionary<UiKey<int>, int> { [key] = 4 };

        Assert.That(keys[new UiKey<int>("tracks")], Is.EqualTo(4));
        Assert.That(keys.ContainsKey(new UiKey<int>("Tracks")), Is.False);
        Assert.That(key, Is.Not.EqualTo(new UiKey<string>("tracks")));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" \t")]
    public void KeysRejectBlankNames(string? name) =>
        Assert.That(() => new UiKey<int>(name!), Throws.InstanceOf<ArgumentException>());

    [Test]
    public async Task DisposalCancelsOnlyTheOwnedLifetime()
    {
        await using var lifetime = new UiLifetime();
        await using var other = new UiLifetime();
        var token = lifetime.Stopping;
        int calls = 0;
        using var registration = token.Register(() => Interlocked.Increment(ref calls));

        await lifetime.DisposeAsync();
        await lifetime.DisposeAsync();

        Assert.That(lifetime.Stopping, Is.EqualTo(token));
        Assert.That(token.IsCancellationRequested, Is.True);
        Assert.That(other.Stopping.IsCancellationRequested, Is.False);
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public async Task OverlappingDisposalsWaitForTheSameCallbacks()
    {
        var lifetime = new UiLifetime();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        TimeSpan timeout = TimeSpan.FromSeconds(10);
        int calls = 0;
        using var registration = lifetime.Stopping.Register(() =>
        {
            Interlocked.Increment(ref calls);
            entered.SetResult();
            if (!release.Wait(timeout)) throw new TimeoutException("The test did not release the callback.");
        });

        Task first = lifetime.DisposeAsync().AsTask();
        Task second;
        try
        {
            await entered.Task.WaitAsync(timeout);
            second = lifetime.DisposeAsync().AsTask();
            Assert.That(first.IsCompleted || second.IsCompleted, Is.False);
        }
        finally
        {
            release.Set();
        }

        await Task.WhenAll(first, second).WaitAsync(timeout);
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void DisposalReportsCallbackFailuresAndRunsTheRemainingCallbacks()
    {
        var lifetime = new UiLifetime();
        var failure = new InvalidOperationException("Callback failed.");
        bool cleanedUp = false;
        using var cleanup = lifetime.Stopping.Register(() => cleanedUp = true);
        using var failing = lifetime.Stopping.Register(() => throw failure);

        var first = Assert.ThrowsAsync<AggregateException>(async () => await lifetime.DisposeAsync());
        var second = Assert.ThrowsAsync<AggregateException>(async () => await lifetime.DisposeAsync());

        Assert.That(first!.InnerExceptions, Is.EqualTo(new[] { failure }));
        Assert.That(second, Is.SameAs(first));
        Assert.That(cleanedUp, Is.True);
    }
}
