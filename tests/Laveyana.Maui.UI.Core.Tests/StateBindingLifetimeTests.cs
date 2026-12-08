using System.ComponentModel;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Collections;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class StateBindingLifetimeTests
{
    [Test]
    public void FirstSubscriptionAndRemovalCanRunOnWorker()
    {
        var model = new BindingLifetimeModel();
        int calls = 0;
        PropertyChangedEventHandler handler = (_, _) => calls++;
        Task.Run(() => model.PropertyChanged += handler).GetAwaiter().GetResult();
        model.Value = 1;
        Assert.That(calls, Is.EqualTo(1));
        Task.Run(() => model.PropertyChanged -= handler).GetAwaiter().GetResult();
        model.Value = 2;
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(Task.Run(() => {
            try { model.Value = 3; return false; }
            catch (InvalidOperationException) { return true; }
        }).GetAwaiter().GetResult(), Is.True);
        Assert.That(model.Value, Is.EqualTo(2));
    }

    [Test]
    public void ConcurrentSubscriptionsAreNotLost()
    {
        var model = new BindingLifetimeModel();
        int calls = 0;
        var handlers = Enumerable.Range(0, 128)
            .Select(_ => new PropertyChangedEventHandler((_, _) => Interlocked.Increment(ref calls))).ToArray();
        Parallel.ForEach(handlers, handler => model.PropertyChanged += handler);
        model.Value = 1;
        Assert.That(calls, Is.EqualTo(handlers.Length));
        Parallel.ForEach(handlers, handler => model.PropertyChanged -= handler);
        model.Value = 2;
        Assert.That(calls, Is.EqualTo(handlers.Length));
    }

    [Test]
    public void ConcurrentRemovalDuringPublicationUsesStableSnapshot()
    {
        var model = new BindingLifetimeModel();
        int calls = 0;
        PropertyChangedEventHandler second = (_, _) => calls++;
        model.PropertyChanged += (_, _) => Task.Run(() => model.PropertyChanged -= second).GetAwaiter().GetResult();
        model.PropertyChanged += second;
        model.Value = 1;
        Assert.That(calls, Is.EqualTo(1));
        model.Value = 2;
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void CollectionAndViewEventsSupportWorkerRemoval()
    {
        var source = new UiObservableCollection<int>();
        using var view = new UiCollectionView<int>(source);
        int calls = 0;
        PropertyChangedEventHandler property = (_, _) => calls++;
        System.Collections.Specialized.NotifyCollectionChangedEventHandler collection = (_, _) => calls++;
        Task.Run(() => {
            source.PropertyChanged += property;
            source.CollectionChanged += collection;
            view.PropertyChanged += property;
            view.CollectionChanged += collection;
        }).GetAwaiter().GetResult();
        source.Add(1);
        Assert.That(calls, Is.EqualTo(6));
        Task.Run(() => {
            source.PropertyChanged -= property;
            source.CollectionChanged -= collection;
            view.PropertyChanged -= property;
            view.CollectionChanged -= collection;
        }).GetAwaiter().GetResult();
        source.Add(2);
        Assert.That(calls, Is.EqualTo(6));
    }
}

[ObservableObject]
internal sealed partial class BindingLifetimeModel
{
    [Observable] public partial int Value { get; set; }
}
