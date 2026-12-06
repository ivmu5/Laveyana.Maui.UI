using System.Runtime.CompilerServices;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class EntityStoreTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    [Test]
    public async Task ParallelRequestsShareOneInstanceAndCancelOnlyOneWaiter()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        int loads = 0;
        await using var store = new EntityStore<int, Entity>(loader: async (id, stopping) =>
        {
            Interlocked.Increment(ref loads);
            started.TrySetResult(stopping);
            await release.Task.WaitAsync(stopping);
            return new Entity(id);
        });

        using var waiting = new CancellationTokenSource();
        var canceled = store.GetAsync(7, waiting.Token).AsTask();
        var all = Enumerable.Range(0, 64).Select(_ => Task.Run(async () => await store.GetAsync(7))).ToArray();
        try
        {
            var sharedToken = await started.Task.WaitAsync(Deadline);
            await waiting.CancelAsync();
            Assert.CatchAsync<OperationCanceledException>(async () => await canceled.WaitAsync(Deadline));
            Assert.That(sharedToken.IsCancellationRequested, Is.False);
        }
        finally { release.TrySetResult(); }

        var instances = await Task.WhenAll(all).WaitAsync(Deadline);
        Assert.That(loads, Is.EqualTo(1));
        Assert.That(instances[0], Is.Not.Null);
        Assert.That(instances, Has.All.SameAs(instances[0]));
        Assert.That(store.TryGet(7, out var existing), Is.True);
        Assert.That(existing, Is.SameAs(instances[0]));
    }

    [Test]
    public async Task RegistrationWinsAConcurrentLoadWithoutReplacingTheCanonicalEntity()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var produced = new TaskCompletionSource<Entity>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var store = new EntityStore<int, Entity>(loader: async (id, stopping) =>
        {
            await release.Task.WaitAsync(stopping);
            var candidate = new Entity(id);
            produced.TrySetResult(candidate);
            return candidate;
        });

        var pending = store.GetAsync(7).AsTask();
        var local = new Entity(7);
        try
        {
            Assert.That(store.Register(local), Is.SameAs(local));
            Assert.That(await pending.WaitAsync(Deadline), Is.SameAs(local));
            Assert.That(store.Register(new Entity(7)), Is.SameAs(local));
        }
        finally { release.TrySetResult(); }

        Assert.That(await produced.Task.WaitAsync(Deadline), Is.Not.SameAs(local));
        Assert.That(await store.GetAsync(7), Is.SameAs(local));
        Assert.That(store.RegistryCount, Is.EqualTo(1));
        Assert.That(store.TryGetDirtyTicket(7, out long ticket), Is.True);
        Assert.That(store.MarkSaved(7, ticket), Is.True);
    }

    [Test]
    public async Task OuterCancellationAndWrongKeysDoNotPoisonALoadSlot()
    {
        int attempts = 0;
        await using var store = new EntityStore<int, Entity>(loader: (id, _) => ++attempts switch
        {
            1 => ValueTask.FromException<Entity?>(new OperationCanceledException()),
            2 => ValueTask.FromResult<Entity?>(new Entity(id + 1)),
            3 => ValueTask.FromResult<Entity?>(null),
            _ => ValueTask.FromResult<Entity?>(new Entity(id)),
        });

        Assert.CatchAsync<OperationCanceledException>(async () => await store.GetAsync(7));
        Assert.That(store.RegistryCount, Is.Zero);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await store.GetAsync(7));
        Assert.That(store.RegistryCount, Is.Zero);
        Assert.That(await store.GetAsync(7), Is.Null);
        Assert.That(store.RegistryCount, Is.Zero);
        Assert.That(await store.GetAsync(7), Is.Not.Null);
        Assert.That(attempts, Is.EqualTo(4));
    }

    [Test]
    public async Task TwoIndependentlyStartedLoadersCannotDeadlockOnEachOther()
    {
        EntityStore<int, Entity>? store = null;
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int entered = 0;
        store = new EntityStore<int, Entity>(loader: async (id, stopping) =>
        {
            if (Interlocked.Increment(ref entered) == 2) bothStarted.TrySetResult();
            await bothStarted.Task.WaitAsync(stopping);
            return await store!.GetAsync(id == 1 ? 2 : 1, stopping);
        });

        await using (store)
        {
            var one = store.GetAsync(1).AsTask();
            var two = store.GetAsync(2).AsTask();
            Assert.ThrowsAsync<InvalidOperationException>(async () => await one.WaitAsync(Deadline));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await two.WaitAsync(Deadline));
            Assert.That(store.RegistryCount, Is.Zero);
        }
    }

    [Test]
    public async Task WeakPromotionKeepsIdentityWhileTheCallerHoldsAnExternalReference()
    {
        int loads = 0;
        await using var store = new EntityStore<int, Entity>(new() { StrongCapacity = 0 }, (id, _) =>
        {
            loads++;
            return ValueTask.FromResult<Entity?>(new Entity(id));
        });

        var instance = await store.GetAsync(3);
        Assert.That(store.StrongCount, Is.Zero);
        var lease = await store.AcquireAsync(3);
        Assert.That(lease!.Entity, Is.SameAs(instance));
        Assert.That(store.StrongCount, Is.EqualTo(1));
        Assert.That(store.TryEvict(3), Is.False);
        lease.Dispose();
        lease.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = lease.Entity);
        Assert.That(store.StrongCount, Is.Zero);
        Assert.That(await store.GetAsync(3), Is.SameAs(instance));
        Assert.That(loads, Is.EqualTo(1));
    }

    [Test]
    public async Task LeaseIsReleasedEvenIfTheRetentionClockFailsDuringDisposal()
    {
        var clock = new InterruptibleClock();
        await using var store = new EntityStore<int, Entity>(new() { StrongCapacity = 0 },
            (id, _) => ValueTask.FromResult<Entity?>(new Entity(id)), clock);
        var lease = await store.AcquireAsync(3);
        Assert.That(store.StrongCount, Is.EqualTo(1));
        clock.Throw = true;

        lease!.Dispose();
        lease.Dispose();

        Assert.That(store.StrongCount, Is.Zero);
        Assert.Throws<ObjectDisposedException>(() => _ = lease.Entity);
    }

    private sealed class InterruptibleClock : TimeProvider
    {
        internal bool Throw { get; set; }
        public override long GetTimestamp() => Throw ? throw new InvalidOperationException("Clock unavailable.") : 1;
    }

    [Test]
    public async Task ConcurrentEvictionAndPromotionPreserveTheExternallyHeldInstance()
    {
        int loads = 0;
        await using var store = new EntityStore<int, Entity>(loader: (id, _) =>
        {
            Interlocked.Increment(ref loads);
            return ValueTask.FromResult<Entity?>(new Entity(id));
        });
        var canonical = await store.GetAsync(4);
        var clients = Enumerable.Range(0, 24).Select(_ => Task.Run(async () =>
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                store.TryEvict(4);
                using var lease = await store.AcquireAsync(4);
                if (!ReferenceEquals(lease!.Entity, canonical)) return false;
            }
            return true;
        })).ToArray();

        Assert.That(await Task.WhenAll(clients).WaitAsync(Deadline), Has.All.True);
        Assert.That(loads, Is.EqualTo(1));
        Assert.That(store.RegistryCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DirtyTicketsAndLeasesPreventEvictionAcrossSaveRaces()
    {
        await using var store = Restorable(new() { StrongCapacity = 0 });
        var entity = store.Register(new Entity(5));
        Assert.That(store.TryGetDirtyTicket(5, out long first), Is.True);
        Assert.That(store.StrongCount, Is.EqualTo(1));
        Assert.That(store.TryEvict(5), Is.False);

        long second = store.MarkDirty(5);
        Assert.That(second, Is.GreaterThan(first));
        Assert.That(store.MarkSaved(5, first), Is.False);
        Assert.That(store.TryAcquire(5, out var lease), Is.True);

        Assert.That(store.MarkSaved(5, second), Is.True);
        Assert.That(store.TryGetDirtyTicket(5, out _), Is.False);
        Assert.That(store.StrongCount, Is.EqualTo(1));
        Assert.That(store.TryEvict(5), Is.False);

        lease!.Dispose();
        Assert.That(store.StrongCount, Is.Zero);
        Assert.That(await store.GetAsync(5), Is.SameAs(entity));
    }

    [Test]
    public async Task RetentionUsesLeastRecentAccessAndMonotonicIdleTime()
    {
        var clock = new FakeTimeProvider();
        await using var store = Restorable(new()
        {
            StrongCapacity = 2,
            IdleTimeToLive = TimeSpan.FromSeconds(10),
        }, clock);
        var first = store.Register(new Entity(1), isDirty: false);
        var second = store.Register(new Entity(2), isDirty: false);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.That(store.TryGet(1, out _), Is.True);
        var third = store.Register(new Entity(3), isDirty: false);
        Assert.That(store.StrongCount, Is.EqualTo(2));
        Assert.That(store.TryEvict(2), Is.False);
        clock.Advance(TimeSpan.FromSeconds(10));
        store.Prune();

        Assert.That(store.StrongCount, Is.Zero);
        Assert.That(store.RegistryCount, Is.EqualTo(3));
        Assert.That(await store.GetAsync(1), Is.SameAs(first));
        GC.KeepAlive(second);
        GC.KeepAlive(third);
    }

    [Test]
    public async Task KeepAliveTakesPrecedenceOverCapacityAndExpiry()
    {
        var clock = new FakeTimeProvider();
        await using var store = Restorable(new()
        {
            StrongCapacity = 0,
            IdleTimeToLive = TimeSpan.Zero,
            KeepAlive = TimeSpan.FromSeconds(10),
        }, clock);
        var entity = store.Register(new Entity(1), isDirty: false);
        clock.Advance(TimeSpan.FromSeconds(9));
        Assert.That(store.TryEvict(1), Is.False);
        store.Prune();
        Assert.That(store.StrongCount, Is.EqualTo(1));
        clock.Advance(TimeSpan.FromSeconds(1));
        store.Prune();
        Assert.That(store.StrongCount, Is.Zero);
        Assert.That(await store.GetAsync(1), Is.SameAs(entity));
    }

    [Test]
    public async Task PruneRemovesCollectedWeakKeysAndReloadsOnlyWhenNeeded()
    {
        await using var store = Restorable(new() { StrongCapacity = 0 });
        var items = Enumerable.Range(0, 400).Select(id => AddWeak(store, id)).ToArray();
        Collect();
        Assert.That(items.Any(item => item.TryGetTarget(out _)), Is.False);
        store.Prune();
        Assert.That(store.RegistryCount, Is.Zero);
        Assert.That(store.StrongCount, Is.Zero);
        Assert.That((await store.GetAsync(1))!.Id, Is.EqualTo(1));
    }

    [Test]
    public async Task RamOnlyStoresRetainCleanEntitiesWithoutARecoverySource()
    {
        await using var store = new EntityStore<int, Entity>(new() { StrongCapacity = 0, IdleTimeToLive = TimeSpan.Zero });
        var weak = AddWeak(store, 1);
        Collect();
        store.Prune();

        Assert.That(weak.TryGetTarget(out var original), Is.True);
        Assert.That(store.TryEvict(1), Is.False);
        Assert.That(store.StrongCount, Is.EqualTo(1));
        Assert.That(await store.GetAsync(1), Is.SameAs(original));
        Assert.That(await store.GetAsync(2), Is.Null);
    }

    [Test]
    public async Task UsesTheSameComparerForLookupRegistrationAndLoadedKeys()
    {
        await using var store = EntityStore<string, string>.WithKeySelector(static key => key, loader: (key, _) => ValueTask.FromResult<string?>(key.ToLowerInvariant()),
            comparer: StringComparer.OrdinalIgnoreCase);
        var instance = await store.GetAsync("Key");
        Assert.That(instance, Is.EqualTo("key"));
        Assert.That(store.Register("KEY"), Is.SameAs(instance));
        Assert.That(store.TryGet("kEy", out var found), Is.True);
        Assert.That(found, Is.SameAs(instance));
    }

    [Test]
    public async Task ClosingTheStoreCancelsActiveWaitersAndJoinsTheLoader()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leaving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new EntityStore<int, Entity>(loader: async (id, stopping) =>
        {
            using var registration = stopping.Register(() => cancelled.TrySetResult());
            entered.TrySetResult();
            await leaving.Task;
            return new Entity(id);
        });
        var pending = store.GetAsync(5).AsTask();
        Task? shutdown = null;
        try
        {
            await entered.Task.WaitAsync(Deadline);
            shutdown = store.DisposeAsync().AsTask();
            await cancelled.Task.WaitAsync(Deadline);
            Assert.That(shutdown.IsCompleted, Is.False);
            Assert.CatchAsync<OperationCanceledException>(async () => await pending.WaitAsync(Deadline));
        }
        finally
        {
            leaving.TrySetResult();
            await (shutdown ?? store.DisposeAsync().AsTask()).WaitAsync(Deadline);
        }
        Assert.That(store.DisposeAsync().AsTask(), Is.SameAs(shutdown));
        Assert.That(store.RegistryCount, Is.Zero);
        Assert.Throws<ObjectDisposedException>(() => store.TryGet(5, out _));
    }

    [Test]
    public async Task GeneratedKeysRespectIndependentSessionLifetimes()
    {
        await using var host = new ServiceCollection()
            .AddLaveyanaUiCore()
            .AddScoped(_ => new EntityStore<int, GeneratedIdentity>(new() { ClosePolicy = UiEntityClosePolicy.Discard }))
            .BuildServiceProvider();
        await using var app = host.GetRequiredService<UiScopeFactory>().CreateApplication();
        var one = app.CreateChild(UiScopeKind.Session);
        var two = app.CreateChild(UiScopeKind.Session);
        var first = one.Services.GetRequiredService<EntityStore<int, GeneratedIdentity>>();
        var second = two.Services.GetRequiredService<EntityStore<int, GeneratedIdentity>>();
        var original = first.Register(new GeneratedDerivedIdentity { Id = 4 });
        var distinct = second.Register(new GeneratedDerivedIdentity { Id = 4 });

        Assert.That(((IUiEntity<int>)original).EntityKey, Is.EqualTo(4));
        Assert.That(await first.GetAsync(4), Is.SameAs(original));
        Assert.That(await second.GetAsync(4), Is.SameAs(distinct));
        Assert.That(distinct, Is.Not.SameAs(original));
        await one.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => first.TryGet(4, out _));
        Assert.That(second.TryGet(4, out _), Is.True);
    }

    [Test]
    public async Task DirtyCloseRefusesWithoutCancellingLoadsAndCanBeRetriedAfterAcknowledgement()
    {
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new EntityStore<int, Entity>(loader: async (id, token) =>
        {
            entered.TrySetResult(token);
            await release.Task.WaitAsync(token);
            return new Entity(id);
        });
        var load = store.GetAsync(3).AsTask();
        var original = store.Register(new Entity(1));
        var second = store.Register(new Entity(2), isDirty: false);
        try
        {
            var loading = await entered.Task.WaitAsync(Deadline);
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            long old = store.MarkDirty(1);
            long latest = store.MarkDirty(1);
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            Assert.That(store.MarkSaved(1, old), Is.False);
            Assert.That(store.DirtyCount, Is.EqualTo(1));
            Assert.Throws<InvalidOperationException>(() => store.DisposeAsync());
            Assert.That(store.IsClosed, Is.False);
            Assert.That(loading.IsCancellationRequested, Is.False);
            Assert.That(load.IsCompleted, Is.False);
            release.TrySetResult();
            Assert.That((await load.WaitAsync(Deadline))?.EntityKey, Is.EqualTo(3));
            Assert.That(store.TryGet(1, out var retained), Is.True);
            Assert.That(retained, Is.SameAs(original));
            Assert.That(store.TryGet(2, out var clean), Is.True);
            Assert.That(clean, Is.SameAs(second));
            Assert.That(store.MarkSaved(1, latest), Is.True);
            Assert.That(store.DirtyCount, Is.Zero);
            var closed = store.DisposeAsync().AsTask();
            Assert.That(store.DisposeAsync().AsTask(), Is.SameAs(closed));
            await closed.WaitAsync(Deadline);
            Assert.That(store.IsClosed, Is.True);
            Assert.That(store.RegistryCount, Is.Zero);
        }
        finally { release.TrySetResult(); await store.CloseAsync(UiEntityClosePolicy.Discard); }
    }

    [Test]
    public async Task ExplicitDiscardAndEphemeralPolicyAllowIntentionalLossOfRamState()
    {
        var durable = new EntityStore<int, Entity>();
        durable.Register(new Entity(1));
        await durable.CloseAsync(UiEntityClosePolicy.Discard);
        Assert.That(durable.DirtyCount, Is.Zero);
        Assert.That(durable.RegistryCount, Is.Zero);
        await using var ram = new EntityStore<int, Entity>(new() { ClosePolicy = UiEntityClosePolicy.Discard });
        ram.Register(new Entity(2));
        Assert.That(ram.DirtyCount, Is.EqualTo(1));
        await ram.DisposeAsync();
        Assert.That(ram.IsClosed, Is.True);
    }

    [Test]
    public async Task ShutdownCancellationCallbackCannotJoinItsOwnStore()
    {
        EntityStore<int, Entity> store = null!;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int rejected = 0;
        store = new EntityStore<int, Entity>(loader: async (id, token) =>
        {
            using var registration = token.Register(() =>
            {
                try { _ = store.DisposeAsync(); }
                catch (InvalidOperationException) { Interlocked.Increment(ref rejected); }
                finally { leave.TrySetResult(); }
            });
            ready.TrySetResult();
            await leave.Task;
            token.ThrowIfCancellationRequested();
            return new Entity(id);
        });
        var load = store.GetAsync(1).AsTask();
        await ready.Task.WaitAsync(Deadline);
        await store.DisposeAsync().AsTask().WaitAsync(Deadline);
        Assert.CatchAsync<OperationCanceledException>(async () => await load.WaitAsync(Deadline));
        Assert.That(rejected, Is.EqualTo(1));
    }

    private static EntityStore<int, Entity> Restorable(UiEntityStoreOptions options, TimeProvider? clock = null) =>
        new(options, static (id, _) => ValueTask.FromResult<Entity?>(new Entity(id)), clock);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Entity> AddWeak(EntityStore<int, Entity> store, int id) =>
        new(store.Register(new Entity(id), isDirty: false));

    private static void Collect()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    private sealed record Entity(int Id) : IUiEntity<int>
    {
        public int EntityKey => Id;
    }
}

[ObservableObject, Entity]
internal partial class GeneratedIdentity
{
    [EntityKey] public int Id { get; init; }
}

[ObservableObject, Entity]
internal sealed partial class GeneratedDerivedIdentity : GeneratedIdentity;
