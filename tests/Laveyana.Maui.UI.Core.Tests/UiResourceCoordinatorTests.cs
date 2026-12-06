using Laveyana.Maui.UI.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class UiResourceCoordinatorTests
{
    private static readonly UiKey<UiResourceGroup> Analysis = new("analysis");
    private static readonly UiKey<UiResourceGroup> Export = new("export");
    private static readonly UiKey<UiResourceGroup> Interactive = new("interactive");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task RequiredResourcesAreGrantedTogetherAndDisjointWorkCanProceed()
    {
        using var coordinator = new UiResourceCoordinator(new(new(3, 1, 1)));
        using var writer = await coordinator.AcquireAsync(new(Export, Writes: 1));
        Task<UiResourceLease> pending = coordinator.AcquireAsync(new(Analysis, 2, 2, 2, Writes: 1)).AsTask();

        Assert.That(pending.IsCompleted, Is.False);
        Assert.That(coordinator.GetUsage(), Is.EqualTo(new UiResourceUsage(new(0, 0, 1), 1)));

        using var reader = await coordinator.AcquireAsync(new(Export, Reads: 1)).AsTask().WaitAsync(Timeout);
        writer.Dispose();
        using var analysis = await pending.WaitAsync(Timeout);

        Assert.That(analysis.Granted, Is.EqualTo(new UiResourceAmounts(2, 0, 1)));
        Assert.That(coordinator.GetUsage(), Is.EqualTo(new UiResourceUsage(new(2, 1, 1), 0)));
    }

    [Test]
    public async Task UsesPreferredCpuUnderCompetitionAndMaximumWithSpareCapacity()
    {
        using var coordinator = new UiResourceCoordinator(new(new(5, 1, 1)));
        using var holder = await coordinator.AcquireAsync(Cpu(5));
        var flexible = new UiResourceRequest(Analysis, 1, 2, 5);
        Task<UiResourceLease> first = coordinator.AcquireAsync(flexible).AsTask();
        Task<UiResourceLease> second = coordinator.AcquireAsync(Cpu(1)).AsTask();
        holder.Dispose();

        using (var a = await first.WaitAsync(Timeout))
        using (var b = await second.WaitAsync(Timeout))
        {
            Assert.That(a.Granted.Cpu, Is.EqualTo(2));
            Assert.That(b.Granted.Cpu, Is.EqualTo(1));
        }

        using var spare = await coordinator.AcquireAsync(flexible);
        Assert.That(spare.Granted.Cpu, Is.EqualTo(5));
    }

    [Test]
    public async Task CriticalWorkCanUseItsReserveWhileOrdinaryWorkWaits()
    {
        using var coordinator = new UiResourceCoordinator(new(new(4, 1, 1), reservedCpu: 1));
        using var holder = await coordinator.AcquireAsync(new(Analysis, 1, 3, 4));
        Task<UiResourceLease> waiting = coordinator.AcquireAsync(Cpu(1)).AsTask();

        using var critical = await coordinator.AcquireAsync(new(Interactive, 1, 2, 2, Priority: UiResourcePriority.Critical))
            .AsTask().WaitAsync(Timeout);
        Assert.That(holder.Granted.Cpu, Is.EqualTo(3));
        Assert.That(critical.Granted.Cpu, Is.EqualTo(1));
        Assert.That(waiting.IsCompleted, Is.False);

        holder.Dispose();
        using var ordinary = await waiting.WaitAsync(Timeout);
        Assert.That(ordinary.Granted.Cpu, Is.EqualTo(1));
    }

    [Test]
    public async Task OlderLargeRequestsKeepTheCapacityTheyNeed()
    {
        using var coordinator = new UiResourceCoordinator(new(new(3, 1, 1)));
        using var holder = await coordinator.AcquireAsync(Cpu(2));
        Task<UiResourceLease> large = coordinator.AcquireAsync(Cpu(3)).AsTask();
        Task<UiResourceLease> small = coordinator.AcquireAsync(Cpu(1)).AsTask();

        Assert.That(small.IsCompleted, Is.False);
        holder.Dispose();
        using var first = await large.WaitAsync(Timeout);
        Assert.That(small.IsCompleted, Is.False);

        first.Dispose();
        using var next = await small.WaitAsync(Timeout);
        Assert.That(next.Granted.Cpu, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SelectsByPriorityThenPromotesAgedRequests(bool age)
    {
        var clock = new FakeTimeProvider();
        using var coordinator = new UiResourceCoordinator(new(new(1, 1, 1)), clock: clock);
        using var holder = await coordinator.AcquireAsync(Cpu(1));
        Task<UiResourceLease> idle = coordinator.AcquireAsync(Cpu(1) with { Priority = UiResourcePriority.Idle }).AsTask();
        if (age) clock.Advance(TimeSpan.FromSeconds(5));
        Task<UiResourceLease> high = coordinator.AcquireAsync(Cpu(1) with { Priority = UiResourcePriority.High }).AsTask();

        holder.Dispose();
        using var first = await (age ? idle : high).WaitAsync(Timeout);
        Assert.That((age ? high : idle).IsCompleted, Is.False);

        first.Dispose();
        using var next = await (age ? high : idle).WaitAsync(Timeout);
        Assert.That(next.Granted.Cpu, Is.EqualTo(1));
    }

    [Test]
    public async Task GroupLimitsKeepOneGroupFromOccupyingTheEntireBudget()
    {
        var definitions = new[] { new UiResourceGroup(Analysis, new(1, 1, 1)) };
        var profile = new UiResourceProfile(new(3, 3, 2), groups: definitions);
        definitions[0] = new(Analysis, new(3, 2, 2));
        using var coordinator = new UiResourceCoordinator(profile);
        using var first = await coordinator.AcquireAsync(new(Analysis, 1, 2, 3, Reads: 1));
        Task<UiResourceLease> moreAnalysis = coordinator.AcquireAsync(new(Analysis, Reads: 1)).AsTask();
        using var export = await coordinator.AcquireAsync(new(Export, 1, 1, 1, Reads: 1, Writes: 1)).AsTask().WaitAsync(Timeout);

        Assert.That(first.Granted, Is.EqualTo(new UiResourceAmounts(1, 1, 0)));
        Assert.That(export.Granted, Is.EqualTo(new UiResourceAmounts(1, 1, 1)));
        Assert.That(moreAnalysis.IsCompleted, Is.False);

        first.Dispose();
        using var next = await moreAnalysis.WaitAsync(Timeout);
        Assert.That(next.Granted.Reads, Is.EqualTo(1));
    }

    [Test]
    public async Task LoweringTheBudgetKeepsExistingLeasesAndResumesEligibleRequests()
    {
        using var coordinator = new UiResourceCoordinator(new(new(2, 1, 1)));
        using var holder = await coordinator.AcquireAsync(Cpu(2));
        Task<UiResourceLease> large = coordinator.AcquireAsync(Cpu(2)).AsTask();
        coordinator.UpdateProfile(new(new(1, 1, 1)));
        Task<UiResourceLease> small = coordinator.AcquireAsync(Cpu(1)).AsTask();

        Assert.That(coordinator.GetUsage(), Is.EqualTo(new UiResourceUsage(new(2, 0, 0), 2)));
        using var reader = await coordinator.AcquireAsync(new(Export, Reads: 1)).AsTask().WaitAsync(Timeout);
        holder.Dispose();
        using var one = await small.WaitAsync(Timeout);
        Assert.That(large.IsCompleted, Is.False);

        coordinator.UpdateProfile(new(new(2, 1, 1)));
        one.Dispose();
        using var two = await large.WaitAsync(Timeout);
        Assert.That(two.Granted.Cpu, Is.EqualTo(2));
    }

    [Test]
    public async Task QueueBoundsCancellationAndShutdownHaveDistinctOutcomes()
    {
        using var coordinator = new UiResourceCoordinator(new(new(1, 1, 1)), queueCapacity: 1);
        using var holder = await coordinator.AcquireAsync(Cpu(1));
        using var cancellation = new CancellationTokenSource();
        Task<UiResourceLease> cancelled = coordinator.AcquireAsync(Cpu(1), cancellation.Token).AsTask();
        Assert.ThrowsAsync<InvalidOperationException>(async () => await coordinator.AcquireAsync(Cpu(1)));

        cancellation.Cancel();
        Assert.CatchAsync<OperationCanceledException>(async () => await cancelled.WaitAsync(Timeout));
        Task<UiResourceLease> closing = coordinator.AcquireAsync(Cpu(1)).AsTask();

        coordinator.Dispose();
        coordinator.Dispose();
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await closing.WaitAsync(Timeout));
        holder.Dispose();
        holder.Dispose();
        Assert.That(coordinator.GetUsage(), Is.EqualTo(new UiResourceUsage()));
    }

    [Test]
    public async Task RacingCancellationAndGrantLeaveNoPermitsHeld()
    {
        using var coordinator = new UiResourceCoordinator(new(new(1, 1, 1)));
        for (int attempt = 0; attempt < 30; attempt++)
        {
            using var holder = await coordinator.AcquireAsync(Cpu(1));
            using var cancellation = new CancellationTokenSource();
            Task<UiResourceLease> waiting = coordinator.AcquireAsync(Cpu(1), cancellation.Token).AsTask();
            await Task.WhenAll(Task.Run(cancellation.Cancel), Task.Run(holder.Dispose)).WaitAsync(Timeout);

            try { using var granted = await waiting.WaitAsync(Timeout); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }

            Assert.That(coordinator.GetUsage(), Is.EqualTo(new UiResourceUsage()));
        }
    }

    [Test]
    public async Task ConcurrentLeasesRespectAllBudgetsAndReturnToZero()
    {
        var capacity = new UiResourceAmounts(4, 2, 1);
        using var coordinator = new UiResourceCoordinator(new(capacity));
        await Task.WhenAll(Enumerable.Range(0, 72).Select(WorkAsync)).WaitAsync(Timeout);
        Assert.That(coordinator.GetUsage(), Is.EqualTo(new UiResourceUsage()));

        async Task WorkAsync(int index)
        {
            var request = new UiResourceRequest(index % 2 == 0 ? Analysis : Export, 1, 1, 2, Reads: 1, Writes: index % 2);
            for (int run = 0; run < 6; run++)
            {
                using var lease = await coordinator.AcquireAsync(request);
                Assert.That(capacity.Covers(coordinator.GetUsage().InUse), Is.True);
                await Task.Yield();
            }
        }
    }

    [Test]
    public void ReportsInvalidProfilesAndRequests()
    {
        var groups = new[] { new UiResourceGroup(Analysis, new(-1, 0, 0)), new UiResourceGroup(Analysis, default) };
        var failure = Assert.Throws<UiConfigurationException>(() => new UiResourceProfile(new(1, -1, 1), 2, groups));
        Assert.That(failure!.Errors.Count, Is.EqualTo(4));

        using var coordinator = new UiResourceCoordinator(new(new(1, 1, 1)));
        Assert.That(() => coordinator.AcquireAsync(new(Analysis, 2, 1, 2)), Throws.ArgumentException);
        Assert.That(() => coordinator.AcquireAsync(new(Analysis)), Throws.ArgumentException);
        Assert.That(() => coordinator.AcquireAsync(Cpu(1) with { Priority = (UiResourcePriority)30 }),
            Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public async Task ApplicationScopesHaveSeparateResourceBudgets()
    {
        await using var host = new ServiceCollection()
            .AddLaveyanaUiCore()
            .AddLaveyanaResources(new(new(1, 1, 1)))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var factory = host.GetRequiredService<UiScopeFactory>();
        await using var one = factory.CreateApplication();
        await using var two = factory.CreateApplication();
        var first = one.Services.GetRequiredService<UiResourceCoordinator>();
        var second = two.Services.GetRequiredService<UiResourceCoordinator>();

        using var oneLease = await first.AcquireAsync(Cpu(1));
        using var twoLease = await second.AcquireAsync(Cpu(1)).AsTask().WaitAsync(Timeout);
        Assert.That(first, Is.SameAs(one.Services.GetRequiredService<UiResourceCoordinator>()));
        Assert.That(second.GetUsage().InUse.Cpu, Is.EqualTo(1));
    }

    [Test]
    public async Task AgedOrdinaryRequestNeverOvertakesCriticalWork()
    {
        var clock = new FakeTimeProvider();
        using var coordinator = new UiResourceCoordinator(new(new(1, 1, 1)), clock: clock);
        using var holder = await coordinator.AcquireAsync(Cpu(1));
        var ordinary = coordinator.AcquireAsync(Cpu(1) with { Priority = UiResourcePriority.Idle }).AsTask();
        clock.Advance(TimeSpan.FromMinutes(1));
        var critical = coordinator.AcquireAsync(Cpu(1) with { Priority = UiResourcePriority.Critical }).AsTask();
        holder.Dispose();
        using var first = await critical.WaitAsync(Timeout);
        Assert.That(ordinary.IsCompleted, Is.False);
        first.Dispose();
        using var next = await ordinary.WaitAsync(Timeout);
    }

    [Test]
    public async Task StrictRequestsRejectImpossibleProfilesButExplicitWaitersResume()
    {
        using var coordinator = new UiResourceCoordinator(new(new(2, 1, 1), reservedCpu: 1));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await coordinator.AcquireAsync(Cpu(2) with { WaitForProfileChanges = false }));
        using var holder = await coordinator.AcquireAsync(Cpu(1));
        var strict = coordinator.AcquireAsync(Cpu(1) with { WaitForProfileChanges = false }).AsTask();
        var flexible = coordinator.AcquireAsync(Cpu(2)).AsTask();
        coordinator.UpdateProfile(new(new(0, 1, 1)));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await strict.WaitAsync(Timeout));
        Assert.That(flexible.IsCompleted, Is.False);
        holder.Dispose();
        coordinator.UpdateProfile(new(new(2, 1, 1)));
        using var next = await flexible.WaitAsync(Timeout);
        Assert.That(next.Granted.Cpu, Is.EqualTo(2));
    }

    private static UiResourceRequest Cpu(int permits) => new(Analysis, permits, permits, permits);
}
