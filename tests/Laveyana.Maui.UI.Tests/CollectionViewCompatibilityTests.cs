using System.Collections.Specialized;
using Laveyana.Maui.UI.State.Collections;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class CollectionViewCompatibilityTests
{
    [Test]
    public void MauiCollectionViewAcceptsTheLiveSourceAndResetNotifications()
    {
        var source = new UiObservableCollection<string>(["hidden", "first"]);
        using var projection = new UiCollectionView<string>(source, new() { Filter = item => item != "hidden" });
        var control = new CollectionView { ItemsSource = projection };
        var changes = new List<NotifyCollectionChangedEventArgs>();
        ((INotifyCollectionChanged)control.ItemsSource).CollectionChanged += (_, change) => changes.Add(change);

        source.InsertRange(0, ["a", "b"]);
        var retained = projection.GetEntry(1).Id;
        source.Move(1, source.Count - 1);

        Assert.That(control.ItemsSource.Cast<string>(), Is.EqualTo(new[] { "a", "first", "b" }));
        Assert.That(projection.IndexOfEntry(retained), Is.EqualTo(2));
        Assert.That(changes[0].Action, Is.EqualTo(NotifyCollectionChangedAction.Reset));
        Assert.That(changes[1].Action, Is.EqualTo(NotifyCollectionChangedAction.Move));
        Assert.That(changes[1].NewItems, Has.Count.EqualTo(1));
    }
}
