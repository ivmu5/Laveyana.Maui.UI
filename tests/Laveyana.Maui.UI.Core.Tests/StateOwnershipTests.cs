using System.Collections.Concurrent;
using System.ComponentModel;
using System.Collections.Specialized;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Collections;
using Laveyana.Maui.UI.State.Transactions;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class StateOwnershipTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    [Test]
    public void ForeignFirstAccessCannotClaimTheGeneratedModelOrCollection()
    {
        var model = new OwnedModel();
        IObservableState state = model;
        OnWorker(() =>
        {
            Assert.Throws<InvalidOperationException>(() => state.CaptureSnapshot());
            Assert.Throws<InvalidOperationException>(() => model.Value = 7);
            Assert.Throws<InvalidOperationException>(() => { _ = model.Items; });
        });

        var initial = state.CaptureSnapshot();
        var items = model.Items;
        Assert.That(model.Items, Is.SameAs(items));
        OnWorker(() => Assert.That(state.CaptureSnapshot(), Is.SameAs(initial)));
        Assert.That(model.Value, Is.Zero);
        Assert.That(items, Is.Empty);
        model.Value = 3;
        items.Add(4);
        Assert.That(state.Revision, Is.EqualTo(1));
        Assert.That(items.Revision, Is.EqualTo(1));
    }

    [Test]
    public void WrongContextCannotMutateOrControlStructuredSubscriptionsOrCommitABatch()
    {
        var model = new OwnedModel();
        IObservableState state = model;
        var items = model.Items;
        int notifications = 0;
        PropertyChangedEventHandler handler = (_, _) => notifications++;
        state.PropertyChanged += handler;
        using var subscription = state.Subscribe(_ => { });
        using var batch = state.BeginUpdate();
        using var collectionBatch = items.BeginUpdate();
        model.Value = 2;
        items.Add(2);

        OnWorker(() =>
        {
            Assert.Throws<InvalidOperationException>(() => model.Value = 2);
            Assert.Throws<InvalidOperationException>(() => model.Value = 5);
            Assert.Throws<InvalidOperationException>(() => { _ = model.Double; });
            Assert.Throws<InvalidOperationException>(() => state.BeginUpdate());
            Assert.Throws<InvalidOperationException>(() => state.Subscribe(_ => { }));
            state.PropertyChanged -= handler;
            state.PropertyChanged += handler;
            Assert.Throws<InvalidOperationException>(subscription.Suspend);
            Assert.Throws<InvalidOperationException>(subscription.Resume);
            Assert.Throws<InvalidOperationException>(subscription.Dispose);
            Assert.Throws<InvalidOperationException>(batch.Dispose);
            Assert.Throws<InvalidOperationException>(() => items.Add(5));
            Assert.Throws<InvalidOperationException>(() => items.BeginUpdate());
            Assert.Throws<InvalidOperationException>(() => items.CaptureEntries());
            Assert.Throws<InvalidOperationException>(collectionBatch.Dispose);
            using var transaction = new UiRamContext().BeginTransaction();
            Assert.Throws<InvalidOperationException>(() => transaction.Set(state, OwnedModelBase.ObservableKeys.Value, 8));
            Assert.Throws<InvalidOperationException>(() => transaction.Edit(items, draft => draft.Clear()));
        });

        Assert.That(state.Revision, Is.Zero);
        Assert.That(items.Revision, Is.Zero);
        batch.Dispose();
        collectionBatch.Dispose();
        Assert.That(model.Double, Is.EqualTo(4));
        Assert.That(state.Revision, Is.EqualTo(1));
        Assert.That(items, Is.EqualTo(new[] { 2 }));
        Assert.That(notifications, Is.EqualTo(2)); // Value and Double, once each.
        OnWorker(() => state.PropertyChanged -= handler);
        model.Value = 3;
        Assert.That(notifications, Is.EqualTo(2));
    }

    [Test]
    public void ExplicitOwnerMarshalsWorkerResultsToBothObserversAndResumesHiddenObserver()
    {
        var dispatcher = new PumpDispatcher();
        var owner = new UiStateOwner(dispatcher);
        var model = owner.Create(() => new OwnedModel());
        IObservableState state = model;
        var items = model.Items;
        var initial = state.CaptureSnapshot();
        var first = new List<long>();
        var second = new List<long>();
        using var one = state.Subscribe(change =>
        {
            owner.VerifyAccess();
            first.Add(change.Snapshot.Revision);
        });
        using var two = state.Subscribe(change =>
        {
            owner.VerifyAccess();
            second.Add(change.Snapshot.Revision);
        });
        two.Suspend();

        var work = Task.Run(async () =>
        {
            Assert.That(state.CaptureSnapshot(), Is.SameAs(initial));
            await owner.InvokeAsync(() =>
            {
                using var batch = state.BeginUpdate();
                model.Value = 5;
                items.Add(5);
            });
        });
        Assert.That(SpinWait.SpinUntil(() => dispatcher.Pending > 0, Deadline), Is.True);
        dispatcher.Drain();
        work.WaitAsync(Deadline).GetAwaiter().GetResult();

        Assert.That(first, Is.EqualTo(new[] { 1L }));
        Assert.That(second, Is.Empty);
        two.Resume();
        Assert.That(second, Is.EqualTo(new[] { 1L }));
        Assert.That(state.CaptureSnapshot().Get(OwnedModel.ObservableKeys.Double), Is.EqualTo(10));
        Assert.That(items, Is.EqualTo(new[] { 5 }));

        var create = Task.Run(async () => await owner.CreateAsync(() => new OwnedModel { Value = 9 }));
        Assert.That(SpinWait.SpinUntil(() => dispatcher.Pending > 0, Deadline), Is.True);
        dispatcher.Drain();
        var loaded = create.WaitAsync(Deadline).GetAwaiter().GetResult();
        Assert.That(loaded.Value, Is.EqualTo(9));
        OnWorker(() => Assert.Throws<InvalidOperationException>(() => loaded.Value = 10));
    }

    [Test]
    public void StandaloneCollectionAndProjectionRejectForeignWritesButAllowEventSubscriptions()
    {
        var source = new UiObservableCollection<int>([1]);
        using var view = new UiCollectionView<int>(source);
        int sourceNotifications = 0;
        int viewNotifications = 0;
        NotifyCollectionChangedEventHandler sourceHandler = (_, _) => sourceNotifications++;
        NotifyCollectionChangedEventHandler viewHandler = (_, _) => viewNotifications++;
        OnWorker(() =>
        {
            source.CollectionChanged += sourceHandler;
            view.CollectionChanged += viewHandler;
            Assert.Throws<InvalidOperationException>(() => source.Add(2));
            Assert.Throws<InvalidOperationException>(view.Refresh);
            Assert.Throws<InvalidOperationException>(view.Dispose);
        });
        source.Add(3);
        Assert.That(view, Is.EqualTo(new[] { 1, 3 }));
        Assert.That(sourceNotifications, Is.EqualTo(1));
        Assert.That(viewNotifications, Is.EqualTo(1));
        OnWorker(() =>
        {
            source.CollectionChanged -= sourceHandler;
            view.CollectionChanged -= viewHandler;
        });
        source.Add(4);
        Assert.That(view, Is.EqualTo(new[] { 1, 3, 4 }));
        Assert.That(sourceNotifications, Is.EqualTo(1));
        Assert.That(viewNotifications, Is.EqualTo(1));
    }

    private static void OnWorker(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); done.TrySetResult(); }
            catch (Exception failure) { done.TrySetException(failure); }
        }) { IsBackground = true };
        thread.Start();
        done.Task.WaitAsync(Deadline).GetAwaiter().GetResult();
    }

    private sealed class PumpDispatcher : IUiDispatcher
    {
        private readonly Thread _owner = Thread.CurrentThread;
        private readonly ConcurrentQueue<Action> _queue = new();
        public bool IsDispatchRequired => !ReferenceEquals(Thread.CurrentThread, _owner);
        public int Pending => _queue.Count;
        public bool TryDispatch(Action callback)
        {
            _queue.Enqueue(callback);
            return true;
        }
        public void Drain()
        {
            while (_queue.TryDequeue(out var callback)) callback();
        }
    }
}

[ObservableObject]
internal partial class OwnedModelBase
{
    [Observable] public partial int Value { get; set; }
}

[ObservableObject]
internal sealed partial class OwnedModel : OwnedModelBase
{
    [ObservableCollection] public partial UiObservableCollection<int> Items { get; }
    [Computed(nameof(Compute), nameof(Value))] public partial int Double { get; }
    private int Compute() => Value * 2;
}
