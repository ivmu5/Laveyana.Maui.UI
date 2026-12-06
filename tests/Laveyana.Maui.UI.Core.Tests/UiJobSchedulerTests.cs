using Laveyana.Maui.UI.Resources;
using Laveyana.Maui.UI.Scheduling;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class UiJobSchedulerTests
{
    private static readonly UiKey<UiResourceGroup> Group = new("tests");
    private static readonly UiJobOptions Cpu = new(new(Group, 1, 1, 1));
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task DependenciesReleaseWorkWithoutHoldingAResourceAndFailureSkipsDependents()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var entered = Signal();
        var release = Signal();
        var first = group.Submit(Cpu, async context =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(context.Stopping);
            return 3;
        });
        var second = group.Submit(Cpu, _ => ValueTask.FromResult(5), dependencies: [first]);
        try
        {
            await entered.Task.WaitAsync(Timeout);
            Assert.That(second.WaitAsync().IsCompleted, Is.False);
            Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage(new(1, 0, 0), 0)));
        }
        finally { release.SetResult(); }

        Assert.That((await Result(second)).Value, Is.EqualTo(5));
        var failure = group.Submit<int>(Cpu, _ => throw new InvalidOperationException("failed"));
        var skipped = group.Submit<int>(Cpu, _ => throw new AssertionException("Dependent callback ran."), dependencies: [failure]);
        Assert.That((await Result(skipped)).Error?.Code, Is.EqualTo("job.dependency"));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task SingleFlightSharesCompatibleWorkAndCallerCancellationLeavesItActive()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources, capacity: 1);
        await using var group = scheduler.CreateGroup(Group);
        var release = Signal();
        UiKey<int> key = new("same-work");
        var job = group.Submit(Cpu, async context =>
        {
            await release.Task.WaitAsync(context.Stopping);
            return 7;
        }, key);
        try
        {
            var shared = group.Submit(Cpu, _ => ValueTask.FromResult(-1), key);
            Assert.That(shared, Is.SameAs(job));
            Assert.That(() => group.Submit(Cpu with { Execution = UiJobExecution.Serial }, _ => ValueTask.FromResult(0), key),
                Throws.TypeOf<InvalidOperationException>());
            Assert.That(() => group.Submit(Cpu, _ => ValueTask.FromResult(0)), Throws.TypeOf<InvalidOperationException>());
            Assert.CatchAsync<OperationCanceledException>(async () => await shared.WaitAsync(new CancellationToken(canceled: true)));
            Assert.That(job.WaitAsync().IsCompleted, Is.False);
        }
        finally { release.SetResult(); }

        Assert.That((await Result(job)).Value, Is.EqualTo(7));
        var fresh = group.Submit(Cpu, _ => ValueTask.FromResult(9), key);
        Assert.That((await Result(fresh)).Value, Is.EqualTo(9));
    }

    [Test]
    public async Task PausedJobReleasesPermitsAndResumesWithANewLease()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var entered = Signal();
        var checkpoint = Signal();
        var job = group.Submit(Cpu, async context =>
        {
            context.ReportProgress(.25);
            entered.SetResult();
            await checkpoint.Task.WaitAsync(context.Stopping);
            await context.CheckpointAsync();
            return context.Granted.Cpu;
        });
        await entered.Task.WaitAsync(Timeout);
        Assert.That(job.Pause(), Is.True);
        Assert.That(job.Pause(), Is.False);
        checkpoint.SetResult();

        try
        {
            var probe = group.Submit(Cpu, _ => ValueTask.FromResult(4));
            Assert.That((await Result(probe)).Value, Is.EqualTo(4));
            using var timeout = new CancellationTokenSource(Timeout);
            while (job.Snapshot.Status != UiJobStatus.Paused) await Task.Delay(1, timeout.Token);
            Assert.That(job.Snapshot, Is.EqualTo(new UiJobSnapshot(UiJobStatus.Paused, 1, .25)));
            Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
        }
        finally { job.Resume(); }

        Assert.That((await Result(job)).Value, Is.EqualTo(1));
        Assert.That(job.Resume(), Is.False);
    }

    [Test]
    public async Task NestedSerialJobsCanRunAtFullCapacity()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var serial = Cpu with { Execution = UiJobExecution.Serial };
        var job = group.Submit(serial, async context =>
        {
            var child = group.Submit(serial, _ => ValueTask.FromResult(8));
            Assert.That(() => child.WaitAsync(), Throws.TypeOf<InvalidOperationException>());
            var childResult = await context.WaitForJobAsync(child);
            return childResult.Value + context.Granted.Cpu;
        });

        Assert.That((await Result(job)).Value, Is.EqualTo(9));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task IdleIoWaitReturnsBothPermitsAndReacquiresThem()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var waiting = Signal();
        var release = Signal();
        var io = new UiJobOptions(new(Group, 1, 1, 1, Reads: 1), UiJobExecution.Io);
        var job = group.Submit(io, async context =>
        {
            await context.AwaitWithoutResourcesAsync(async token =>
            {
                waiting.SetResult();
                await release.Task.WaitAsync(token);
                return 0;
            });
            return context.Granted;
        });
        await waiting.Task.WaitAsync(Timeout);

        try
        {
            Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
            var other = group.Submit(io, context => ValueTask.FromResult(context.Granted));
            Assert.That((await Result(other)).Value, Is.EqualTo(new UiResourceAmounts(1, 1, 0)));
        }
        finally { release.SetResult(); }

        Assert.That((await Result(job)).Value, Is.EqualTo(new UiResourceAmounts(1, 1, 0)));
    }

    [Test]
    public async Task NestedWaitRejectsAnIndirectCycle()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var release = new TaskCompletionSource<UiJobHandle<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var parent = group.Submit(Cpu, async context =>
        {
            var child = await release.Task.WaitAsync(context.Stopping);
            var result = await context.WaitForJobAsync(child);
            return result.Value;
        });
        var dependent = group.Submit(Cpu, _ => ValueTask.FromResult(2), dependencies: [parent]);
        release.SetResult(dependent);

        Assert.That((await Result(parent)).Error?.Message, Does.Contain("cycle"));
        Assert.That((await Result(dependent)).Error?.Code, Is.EqualTo("job.dependency"));
    }

    [Test]
    public async Task RetriesUseTheClockAndReturnPermitsBetweenAttempts()
    {
        using var resources = CreateResources();
        var clock = new ObservedClock();
        await using var scheduler = new UiJobScheduler(resources, clock: clock);
        await using var group = scheduler.CreateGroup(Group);
        int attempts = 0;
        var retry = new UiJobRetryPolicy(2, TimeSpan.FromSeconds(5), error => error is IOException);
        var job = group.Submit(Cpu with { Retry = retry }, _ =>
        {
            if (++attempts == 1) throw new IOException("retryable");
            return ValueTask.FromResult(11);
        });
        await clock.TimerCreated.WaitAsync(Timeout);

        Assert.That(job.Snapshot.Status, Is.EqualTo(UiJobStatus.WaitingForRetry));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.That(job.WaitAsync().IsCompleted, Is.False);
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.That((await Result(job)).Value, Is.EqualTo(11));
        Assert.That(job.Snapshot.Attempt, Is.EqualTo(2));
    }

    [Test]
    public async Task CancellingAResourceWaitProducesOneTerminalResult()
    {
        using var resources = CreateResources();
        using var holder = await resources.AcquireAsync(Cpu.Request);
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var job = group.Submit<int>(Cpu, _ => throw new AssertionException("Cancelled callback ran."));
            await Task.WhenAll(job.CancelAsync().AsTask(), job.CancelAsync().AsTask()).WaitAsync(Timeout);
            var result = await Result(job);
            Assert.That(result.Status, Is.EqualTo(UiResultStatus.Cancelled));
            Assert.That(await Result(job), Is.SameAs(result));
            Assert.That(job.Snapshot.Status, Is.EqualTo(UiJobStatus.Cancelled));
            Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage(new(1, 0, 0), 0)));
        }
    }

    [Test]
    public async Task CompletionAndCancellationRacesPublishOneResultAndReleasePermits()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var entered = Signal();
            var finish = Signal();
            var job = group.Submit(Cpu, async context =>
            {
                entered.SetResult();
                await finish.Task.WaitAsync(context.Stopping);
                return 9;
            });
            await entered.Task.WaitAsync(Timeout);
            await Task.WhenAll(Task.Run(finish.SetResult), Task.Run(async () => await job.CancelAsync())).WaitAsync(Timeout);

            var result = await Result(job);
            Assert.That(result.Status, Is.AnyOf(UiResultStatus.Succeeded, UiResultStatus.Cancelled));
            Assert.That(await Result(job), Is.SameAs(result));
            Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
        }
    }

    [Test]
    public async Task ApplicationDisposalCancelsGroupsAndWaitsForTheirWork()
    {
        await using var host = new ServiceCollection()
            .AddLaveyanaUiCore()
            .AddLaveyanaResources(new(new(1, 1, 1)))
            .AddLaveyanaJobs()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        await using var application = host.GetRequiredService<UiScopeFactory>().CreateApplication();
        var scheduler = application.Services.GetRequiredService<UiJobScheduler>();
        var resources = application.Services.GetRequiredService<UiResourceCoordinator>();
        var group = scheduler.CreateGroup(Group);
        var entered = Signal();
        var job = group.Submit(Cpu, async context =>
        {
            entered.SetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, context.Stopping);
            return 3;
        });
        await entered.Task.WaitAsync(Timeout);

        await application.DisposeAsync().AsTask().WaitAsync(Timeout);
        Assert.That((await Result(job)).Status, Is.EqualTo(UiResultStatus.Cancelled));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
        Assert.That(() => group.Submit(Cpu, _ => ValueTask.FromResult(1)), Throws.TypeOf<ObjectDisposedException>());
    }

    [Test]
    public async Task RunningJobCannotJoinItsOwnGroupOrSchedulerShutdown()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var job = group.Submit(Cpu, _ =>
        {
            Assert.That(() => group.DisposeAsync(), Throws.TypeOf<InvalidOperationException>());
            Assert.That(() => scheduler.DisposeAsync(), Throws.TypeOf<InvalidOperationException>());
            return ValueTask.FromResult(17);
        });
        Assert.That((await Result(job)).Value, Is.EqualTo(17));
        var probe = group.Submit(Cpu, _ => ValueTask.FromResult(4));
        Assert.That((await Result(probe)).Value, Is.EqualTo(4));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task RequestGroupStopFromItsOwnJobClosesAdmissionAndExternalOwnerCanJoin()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var stopped = Signal();
        var leave = Signal();
        var job = group.Submit(Cpu, async _ =>
        {
            group.RequestStop();
            group.RequestStop();
            stopped.TrySetResult();
            await leave.Task;
            return 1;
        });
        try
        {
            await stopped.Task.WaitAsync(Timeout);
            var closing = group.DisposeAsync().AsTask();
            Assert.That(closing.IsCompleted, Is.False);
            Assert.That(group.DisposeAsync().AsTask(), Is.SameAs(closing));
            Assert.That(() => group.Submit(Cpu, _ => ValueTask.FromResult(2)), Throws.TypeOf<ObjectDisposedException>());
            leave.TrySetResult();
            await closing.WaitAsync(Timeout);
        }
        finally { leave.TrySetResult(); }
        Assert.That((await Result(job)).Status, Is.EqualTo(UiResultStatus.Cancelled));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task RequestSchedulerStopFromJobCancelsOtherGroupsAndDoesNotJoinItself()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var first = scheduler.CreateGroup(Group);
        await using var second = scheduler.CreateGroup(Group);
        var entered = Signal();
        var stop = Signal();
        var initiator = first.Submit(Cpu, async _ =>
        {
            entered.SetResult();
            await stop.Task;
            scheduler.RequestStop();
            return 1;
        });
        try
        {
            await entered.Task.WaitAsync(Timeout);
            var queued = second.Submit<int>(Cpu, _ => throw new AssertionException("Queued work ran during shutdown."));
            stop.TrySetResult();
            Assert.That((await Result(initiator)).Status, Is.EqualTo(UiResultStatus.Cancelled));
            await scheduler.DisposeAsync().AsTask().WaitAsync(Timeout);
            Assert.That((await Result(queued)).Status, Is.EqualTo(UiResultStatus.Cancelled));
            Assert.That(() => scheduler.CreateGroup(Group), Throws.TypeOf<ObjectDisposedException>());
            Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
        }
        finally { stop.TrySetResult(); }
    }

    [Test]
    public async Task CancellationCallbacksCannotJoinTheirUnfinishedJobOrShutdown()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var registered = Signal();
        var release = Signal();
        var target = new TaskCompletionSource<UiJobHandle<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        int checks = 0;
        var job = group.Submit(Cpu, async context =>
        {
            var self = await target.Task.WaitAsync(context.Stopping);
            // Keep the registration through terminal cleanup, including after the main callback returns.
            _ = context.Stopping.Register(() =>
            {
                Assert.That(() => self.WaitAsync(), Throws.TypeOf<InvalidOperationException>());
                Assert.That(() => self.CancelAsync(), Throws.TypeOf<InvalidOperationException>());
                Assert.That(() => group.DisposeAsync(), Throws.TypeOf<InvalidOperationException>());
                Assert.That(() => scheduler.DisposeAsync(), Throws.TypeOf<InvalidOperationException>());
                Interlocked.Increment(ref checks);
            });
            registered.SetResult();
            await release.Task;
            return 7;
        });
        target.SetResult(job);
        try { await registered.Task.WaitAsync(Timeout); }
        finally { release.TrySetResult(); }
        Assert.That((await Result(job)).Value, Is.EqualTo(7));
        Assert.That(checks, Is.EqualTo(1));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task RetryPolicyCannotJoinSchedulerShutdownAndFailureReturnsAllPermits()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var retry = new UiJobRetryPolicy(2, TimeSpan.Zero, _ =>
        {
            Assert.That(() => scheduler.DisposeAsync(), Throws.TypeOf<InvalidOperationException>());
            return false;
        });
        var job = group.Submit<int>(Cpu with { Retry = retry }, _ => throw new IOException("expected"));
        Assert.That((await Result(job)).Error?.Message, Is.EqualTo("expected"));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task JobMayRequestItsOwnCancellationWithoutJoiningCallbacks()
    {
        using var resources = CreateResources();
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var target = new TaskCompletionSource<UiJobHandle<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = group.Submit(Cpu, async context =>
        {
            var self = await target.Task.WaitAsync(context.Stopping);
            self.RequestCancellation();
            return 1;
        });
        target.SetResult(job);
        Assert.That((await Result(job)).Status, Is.EqualTo(UiResultStatus.Cancelled));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task ManagedParallelWorkShrinksAtWaveBoundaryAndNeverLosesItems()
    {
        using var resources = new UiResourceCoordinator(new(new(3, 1, 1)));
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var allEntered = Signal();
        var release = Signal();
        var processed = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();
        var degrees = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();
        int active = 0, firstWave = 0;
        var job = group.Submit(new UiJobOptions(new(Group, 1, 3, 3)), async context =>
        {
            await context.ForEachAsync(Enumerable.Range(0, 8), async (item, token) =>
            {
                Interlocked.Increment(ref active);
                try
                {
                    degrees[item] = context.Granted.Cpu;
                    if (item < 3)
                    {
                        if (Interlocked.Increment(ref firstWave) == 3) allEntered.TrySetResult();
                        await release.Task.WaitAsync(token);
                    }
                    else Assert.That(Volatile.Read(ref active), Is.EqualTo(1));
                    Assert.That(() => context.CheckpointAsync().AsTask().GetAwaiter().GetResult(),
                        Throws.TypeOf<InvalidOperationException>());
                    processed.AddOrUpdate(item, 1, static (_, count) => count + 1);
                }
                finally { Interlocked.Decrement(ref active); }
            });
            return processed.Count;
        });
        try
        {
            await allEntered.Task.WaitAsync(Timeout);
            resources.UpdateProfile(new(new(1, 1, 1)));
            Assert.That(resources.GetUsage().InUse.Cpu, Is.EqualTo(3));
        }
        finally { release.TrySetResult(); }
        Assert.That((await Result(job)).Value, Is.EqualTo(8));
        Assert.That(processed.Values, Has.All.EqualTo(1));
        Assert.That(degrees.Where(pair => pair.Key < 3).Select(pair => pair.Value), Has.All.EqualTo(3));
        Assert.That(degrees.Where(pair => pair.Key >= 3).Select(pair => pair.Value), Has.All.EqualTo(1));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task CheckpointYieldsToCriticalWorkAndRecoversSpareCapacity()
    {
        using var resources = new UiResourceCoordinator(new(new(3, 1, 1)));
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var started = Signal();
        var checkpoint = Signal();
        var criticalEntered = Signal();
        var criticalRelease = Signal();
        var ordinary = group.Submit(new UiJobOptions(new(Group, 1, 3, 3, Priority: UiResourcePriority.Low)), async context =>
        {
            started.SetResult();
            await checkpoint.Task.WaitAsync(context.Stopping);
            await context.CheckpointAsync();
            return context.Granted.Cpu;
        });
        try
        {
            await started.Task.WaitAsync(Timeout);
            var critical = group.Submit(new UiJobOptions(new(Group, 3, 3, 3, Priority: UiResourcePriority.Critical)), async context =>
            {
                criticalEntered.SetResult();
                await criticalRelease.Task.WaitAsync(context.Stopping);
                return 3;
            });
            using var timeout = new CancellationTokenSource(Timeout);
            while (resources.GetUsage().Pending != 1) await Task.Delay(1, timeout.Token);
            checkpoint.TrySetResult();
            await criticalEntered.Task.WaitAsync(Timeout);
            Assert.That(ordinary.WaitAsync().IsCompleted, Is.False);
            criticalRelease.TrySetResult();
            Assert.That((await Result(critical)).Value, Is.EqualTo(3));
            Assert.That((await Result(ordinary)).Value, Is.EqualTo(3));
        }
        finally { checkpoint.TrySetResult(); criticalRelease.TrySetResult(); }
    }

    [Test]
    public async Task ReprioritizingAQueuedJobChangesItsNextGrant()
    {
        using var resources = CreateResources();
        using var holder = await resources.AcquireAsync(Cpu.Request);
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var release = Signal();
        var first = group.Submit(Cpu with { Request = Cpu.Request with { Priority = UiResourcePriority.High } },
            async context => { await release.Task.WaitAsync(context.Stopping); return 1; });
        var second = group.Submit(Cpu, _ => ValueTask.FromResult(2));
        try
        {
            using var timeout = new CancellationTokenSource(Timeout);
            while (resources.GetUsage().Pending != 2) await Task.Delay(1, timeout.Token);
            scheduler.SetPriority(second, UiResourcePriority.Critical);
            Assert.That(second.Priority, Is.EqualTo(UiResourcePriority.Critical));
            holder.Dispose();
            Assert.That((await Result(second)).Value, Is.EqualTo(2));
            release.TrySetResult();
            Assert.That((await Result(first)).Value, Is.EqualTo(1));
        }
        finally { holder.Dispose(); release.TrySetResult(); }
    }

    [Test]
    public async Task FailedParallelWaveJoinsStartedWorkersBeforeReturningPermits()
    {
        using var resources = new UiResourceCoordinator(new(new(2, 1, 1)));
        await using var scheduler = new UiJobScheduler(resources);
        await using var group = scheduler.CreateGroup(Group);
        var entered = Signal();
        var stopped = Signal();
        var job = group.Submit(new UiJobOptions(new(Group, 1, 2, 2)), async context =>
        {
            await context.ForEachAsync(new[] { 0, 1 }, async (item, token) =>
            {
                if (item == 0)
                {
                    await entered.Task.WaitAsync(token);
                    throw new IOException("worker failed");
                }
                entered.SetResult();
                try { await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token); }
                finally { stopped.TrySetResult(); }
            });
            return 0;
        });
        Assert.That((await Result(job)).Status, Is.EqualTo(UiResultStatus.Failed));
        Assert.That(stopped.Task.IsCompletedSuccessfully, Is.True);
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test, Category("Stress")]
    public async Task RepeatedBoundedAdmissionCancellationAndProfileChangesReturnEveryPermit()
    {
        const int rounds = 16, batchSize = 64;
        using var resources = new UiResourceCoordinator(new(new(0, 1, 1)));
        await using var scheduler = new UiJobScheduler(resources, capacity: batchSize);
        await using var group = scheduler.CreateGroup(Group);
        var started = System.Diagnostics.Stopwatch.StartNew();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        int active = 0, succeeded = 0, cancelled = 0;
        var executed = new int[rounds * batchSize];

        for (int round = 0; round < rounds; round++)
        {
            resources.UpdateProfile(new(new(0, 1, 1)));
            int budget = round % 2 == 0 ? 1 : 4;
            int observedPeak = 0;
            var jobs = new UiJobHandle<int>[batchSize];
            // Zero budget makes admission and cancellation deterministic, regardless of ThreadPool timing.
            await Task.WhenAll(Enumerable.Range(0, batchSize).Select(index => Task.Run(() =>
            {
                int id = round * batchSize + index;
                jobs[index] = group.Submit(Cpu, async context =>
                {
                    int current = Interlocked.Increment(ref active);
                    try
                    {
                        int old;
                        do { old = Volatile.Read(ref observedPeak); }
                        while (current > old && Interlocked.CompareExchange(ref observedPeak, current, old) != old);
                        if (current > budget) throw new InvalidOperationException("CPU budget exceeded.");
                        Interlocked.Increment(ref executed[id]);
                        await Task.Yield();
                        context.Stopping.ThrowIfCancellationRequested();
                        return id;
                    }
                    finally { Interlocked.Decrement(ref active); }
                });
            }, deadline.Token))).WaitAsync(deadline.Token);

            Assert.That(() => group.Submit(Cpu, _ => ValueTask.FromResult(-1)), Throws.TypeOf<InvalidOperationException>());
            for (int i = 0; i < jobs.Length; i++)
            {
                if (i % 4 == 0) jobs[i].RequestCancellation();
                else if (i % 3 == 0) scheduler.SetPriority(jobs[i], UiResourcePriority.High);
            }
            // Join cancelled jobs before reopening the budget so none can execute their callback.
            await Task.WhenAll(jobs.Where((_, i) => i % 4 == 0)
                .Select(job => job.WaitAsync().AsTask())).WaitAsync(deadline.Token);

            resources.UpdateProfile(new(new(budget, 1, 1)));
            var results = await Task.WhenAll(jobs.Select(job => job.WaitAsync().AsTask())).WaitAsync(deadline.Token);
            for (int i = 0; i < results.Length; i++)
            {
                int id = round * batchSize + i;
                if (i % 4 == 0)
                {
                    Assert.That(results[i].Status, Is.EqualTo(UiResultStatus.Cancelled), $"job {id}");
                    Assert.That(executed[id], Is.Zero);
                    cancelled++;
                }
                else
                {
                    Assert.That(results[i].Status, Is.EqualTo(UiResultStatus.Succeeded), results[i].Error?.Message);
                    Assert.That(results[i].Value, Is.EqualTo(id));
                    Assert.That(executed[id], Is.EqualTo(1));
                    succeeded++;
                }
            }
            Assert.That(observedPeak, Is.InRange(1, budget));
            Assert.That(active, Is.Zero);
            Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
            Assert.That(scheduler.GetUsage(), Is.EqualTo(new UiJobUsage(0, 0, 0, batchSize)));
        }
        TestContext.WriteLine($"Jobs: {succeeded} succeeded, {cancelled} cancelled; {started.Elapsed.TotalMilliseconds:F1} ms");
        Assert.That(succeeded + cancelled, Is.EqualTo(rounds * batchSize));
    }

    private static UiResourceCoordinator CreateResources() => new(new(new(1, 1, 1)));
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static Task<UiResult<T>> Result<T>(UiJobHandle<T> job) => job.WaitAsync().AsTask().WaitAsync(Timeout);

    private sealed class ObservedClock : TimeProvider
    {
        private readonly FakeTimeProvider _clock = new();
        private readonly TaskCompletionSource _created = Signal();

        public Task TimerCreated => _created.Task;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = _clock.CreateTimer(callback, state, dueTime, period);
            _created.TrySetResult();
            return timer;
        }

        public void Advance(TimeSpan by) => _clock.Advance(by);
    }
}
