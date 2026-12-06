using System.Runtime.CompilerServices;
using Laveyana.Maui.UI.State;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class ObservableStateCoreTests
{
    private static readonly UiKey<int> First = new("First");
    private static readonly UiKey<int> Second = new("Second");

    [Test]
    public void NestedUpdatesPublishOneRevisionAndEvaluateTheGraphOnce()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 1);
        var second = state.Register(Second, 2);
        UiKey<int> sumKey = new("Sum");
        UiKey<int> doubledKey = new("Doubled");
        int sums = 0, doubles = 0;
        var sum = state.RegisterComputed(sumKey, () => { sums++; return first.Value + second.Value; }, first, second);
        state.RegisterComputed(doubledKey, () => { doubles++; return sum.Value * 2; }, sum);
        state.Seal();
        var notifications = new List<string?>();
        var sets = new List<UiStateChangeSet>();
        state.PropertyChanged += (_, args) =>
        {
            Assert.That(state.CaptureSnapshot().Get(doubledKey), Is.EqualTo(14));
            notifications.Add(args.PropertyName);
        };
        using var subscription = state.Subscribe(sets.Add);

        using (state.BeginUpdate())
        {
            state.Set(first, 4);
            using (state.BeginUpdate()) state.Set(second, 3);
            Assert.That(state.CaptureSnapshot().Get(sumKey), Is.EqualTo(3));
            Assert.That(notifications, Is.Empty);
        }

        Assert.That(notifications, Is.EqualTo(new[] { "First", "Second", "Sum", "Doubled" }));
        Assert.That(state.Revision, Is.EqualTo(1));
        Assert.That(sums, Is.EqualTo(2));
        Assert.That(doubles, Is.EqualTo(2));
        Assert.That(sets.Single().Changes[0], Is.EqualTo(new UiPropertyChange("First", 1, 4)));
    }

    [Test]
    public void RestoringTheOriginalValueKeepsTheRevisionAndComputedCache()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 1);
        int evaluations = 0;
        state.RegisterComputed(Second, () => { evaluations++; return first.Value * 2; }, first);
        state.Seal();
        var snapshot = state.CaptureSnapshot();
        using var subscription = state.Subscribe(_ => Assert.Fail("An unchanged batch was published."));

        Assert.That(state.Set(first, 1), Is.False);
        var batch = state.BeginUpdate();
        state.Set(first, 2);
        state.Set(first, 1);
        batch.Dispose();
        batch.Dispose();

        Assert.That(state.CaptureSnapshot(), Is.SameAs(snapshot));
        Assert.That(evaluations, Is.EqualTo(1));
    }

    [Test]
    public void AComputedValueWithTheSameResultDoesNotInvalidateItsDependents()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 2);
        var parity = state.RegisterComputed(new UiKey<int>("Parity"), () => first.Value % 2, first);
        int downstreamEvaluations = 0;
        state.RegisterComputed(new UiKey<int>("Derived"), () => { downstreamEvaluations++; return parity.Value + 1; }, parity);
        state.Seal();
        var changes = new List<UiStateChangeSet>();
        using var subscription = state.Subscribe(changes.Add);

        state.Set(first, 4);

        Assert.That(downstreamEvaluations, Is.EqualTo(1));
        Assert.That(changes.Single().Changes, Is.EqualTo(new[] { new UiPropertyChange("First", 2, 4) }));
    }

    [Test]
    public void SubscriptionReplayIsLocalAndOverflowRefreshesFromTheSnapshot()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 0);
        state.Seal();
        var seen = new List<UiStateChangeSet>();
        int propertyChanges = 0;
        state.PropertyChanged += (_, _) => propertyChanges++;
        using var subscription = state.Subscribe(seen.Add, pendingCapacity: 2);

        subscription.Suspend();
        state.Set(first, 1);
        state.Set(first, 2);
        Assert.That(seen, Is.Empty);
        subscription.Resume();
        Assert.That(seen.Select(change => change.Snapshot.Revision), Is.EqualTo(new[] { 1L, 2L }));

        seen.Clear();
        subscription.Suspend();
        state.Set(first, 3);
        state.Set(first, 4);
        state.Set(first, 5);
        subscription.Resume();

        var invalidated = seen.Single();
        Assert.That(invalidated.IsInvalidation, Is.True);
        Assert.That(invalidated.Snapshot.Get(First), Is.EqualTo(5));
        Assert.That(propertyChanges, Is.EqualTo(5));
        subscription.Dispose();
        state.Set(first, 6);
        Assert.That(seen.Count, Is.EqualTo(1));
    }

    [Test]
    public void ReentrantWritesPreserveDeliveryOrderDuringReplay()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 0);
        state.Seal();
        var revisions = new List<long>();
        using var subscription = state.Subscribe(change =>
        {
            revisions.Add(change.Snapshot.Revision);
            if (change.Snapshot.Revision == 1) state.Set(first, 3);
        });

        subscription.Suspend();
        state.Set(first, 1);
        state.Set(first, 2);
        subscription.Resume();

        Assert.That(revisions, Is.EqualTo(new[] { 1L, 2L, 3L }));
    }

    [Test]
    public void AFailedEvaluationKeepsTheCommittedSnapshotAndCanBeReevaluated()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 0);
        var second = state.RegisterComputed(Second, () => first.Value * 2, first);
        bool fail = false;
        state.RegisterComputed(new UiKey<int>("Third"), () => fail ? throw new InvalidOperationException("Evaluation failed.") : second.Value, second);
        state.Seal();
        var snapshot = state.CaptureSnapshot();

        fail = true;
        Assert.Throws<InvalidOperationException>(() => state.Set(first, 1));
        Assert.That(state.CaptureSnapshot(), Is.SameAs(snapshot));
        Assert.That(first.Value, Is.Zero);
        Assert.That(second.Value, Is.Zero);

        fail = false;
        state.Set(first, 0);
        Assert.That(state.Revision, Is.Zero);
        Assert.That(second.Value, Is.Zero);
        state.Set(first, 2);
        Assert.That(state.CaptureSnapshot().Get(Second), Is.EqualTo(4));
    }

    [Test]
    public void ObserverFailureLeavesTheCommitAndOtherObserversIntact()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 0);
        state.Seal();
        var error = new InvalidOperationException("Observer failed.");
        state.PropertyChanged += (_, _) => throw error;
        var seen = new List<UiStateChangeSet>();
        using var subscription = state.Subscribe(seen.Add);

        var failure = Assert.Throws<AggregateException>(() => state.Set(first, 1));

        Assert.That(failure!.InnerExceptions, Is.EqualTo(new[] { error }));
        Assert.That(seen.Single().Snapshot.Get(First), Is.EqualTo(1));
        Assert.That(state.Revision, Is.EqualTo(1));
    }

    [Test]
    public void BackgroundSnapshotsContainOneConsistentBatch()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 0);
        var second = state.Register(Second, 0);
        state.Seal();
        using var finished = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = Task.Run(() =>
        {
            started.SetResult();
            while (!finished.IsCancellationRequested)
            {
                var snapshot = state.CaptureSnapshot();
                if (snapshot.Get(First) != snapshot.Get(Second)) throw new AssertionException("Snapshot exposed part of a batch.");
            }
        });

        try
        {
            started.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            for (int i = 1; i <= 500; i++)
            {
                using var batch = state.BeginUpdate();
                state.Set(first, i);
                state.Set(second, i);
            }
        }
        finally { finished.Cancel(); }

        reading.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        Assert.That(state.Revision, Is.EqualTo(500));
    }

    [Test]
    public void ProtectsOwnershipAndRejectsUnknownDependencyNodes()
    {
        var dispatcher = new OwnerDispatcher();
        var state = new ObservableStateCore(owner: dispatcher);
        var first = state.Register(First, 1);
        var other = new ObservableStateCore().Register(First, 0);
        Assert.That(() => state.RegisterComputed(Second, () => other.Value, other), Throws.ArgumentException);
        state.Seal();
        dispatcher.IsDispatchRequired = true;
        Assert.That(() => state.Set(first, 2), Throws.TypeOf<InvalidOperationException>());
        Assert.That(() => state.Subscribe(_ => { }), Throws.TypeOf<InvalidOperationException>());
        Assert.That(state.CaptureSnapshot().Get(First), Is.EqualTo(1));
    }

    [Test]
    public void ObserverHandlesCanBeCollectedWithTheirPage()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 0);
        state.Seal();
        var page = AttachPage(state);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        state.Set(first, 1);

        Assert.That(page.IsAlive, Is.False);
        GC.KeepAlive(state);
    }

    [Test]
    public void OrdinaryReadsAndUnchangedSettersAllocateNoManagedMemory()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 1);
        state.Seal();
        for (int i = 0; i < 1_000; i++) state.Set(first, 1);

        long start = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 10_000; i++)
        {
            sum += first.Value;
            state.Set(first, 1);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.That(sum, Is.EqualTo(10_000));
        Assert.That(bytes, Is.Zero);
    }

    [Test]
    public void FailedGeneratedBatchRestoresBackingFieldsAndComputedValuesWithoutPublishing()
    {
        var model = new FailingObservableModel { First = 1, Second = 2 };
        IObservableState state = model;
        var snapshot = state.CaptureSnapshot();
        using var subscription = state.Subscribe(_ => Assert.Fail("Rejected values were published."));
        Assert.Throws<InvalidOperationException>(() => model.First = -1);
        Assert.That(model.First, Is.EqualTo(1));
        Assert.That(model.Total, Is.EqualTo(3));
        Assert.That(state.CaptureSnapshot(), Is.SameAs(snapshot));

        var batch = state.BeginUpdate();
        model.First = 10;
        model.Second = -1;
        Assert.Throws<InvalidOperationException>(batch.Dispose);
        Assert.That(model.First, Is.EqualTo(1));
        Assert.That(model.Second, Is.EqualTo(2));
        Assert.That(model.Total, Is.EqualTo(3));
        Assert.That(state.CaptureSnapshot(), Is.SameAs(snapshot));
        subscription.Dispose();
        model.First = 5;
        Assert.That(model.Total, Is.EqualTo(7));
        Assert.That(state.Revision, Is.EqualTo(snapshot.Revision + 1));
    }

    [Test]
    public void RealChangeAllocationSampleKeepsSnapshotsAndOldValuesCorrect()
    {
        var state = new ObservableStateCore();
        var first = state.Register(First, 0);
        state.Seal();
        for (int i = 1; i <= 1000; i++) state.Set(first, i);
        var previous = state.CaptureSnapshot();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1001; i <= 6000; i++) state.Set(first, i);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.WriteLine($"Changed int source, no external observers: {bytes / 5000.0:F2} B/commit");
        Assert.That(previous.Get(First), Is.EqualTo(1000));
        Assert.That(state.CaptureSnapshot().Get(First), Is.EqualTo(6000));
        Assert.That(state.Revision, Is.EqualTo(6000));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AttachPage(ObservableStateCore state) => new(new PageObserver(state));

    private sealed class PageObserver
    {
        public PageObserver(ObservableStateCore state) => Subscription = state.Subscribe(change => Revision = change.Snapshot.Revision);
        public IUiStateSubscription Subscription { get; }
        public long Revision { get; private set; }
    }

    private sealed class OwnerDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired { get; set; }
        public bool TryDispatch(Action callback) => throw new NotSupportedException();
    }
}

[ObservableObject]
internal sealed partial class FailingObservableModel
{
    [Observable] public partial int First { get; set; }
    [Observable] public partial int Second { get; set; }
    [Computed(nameof(Compute), nameof(First), nameof(Second))] public partial int Total { get; }
    private int Compute() => First < 0 || Second < 0 ? throw new InvalidOperationException("Negative value") : First + Second;
}
