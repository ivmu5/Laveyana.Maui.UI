using Laveyana.Maui.UI.Layout;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class VirtualListTests
{
    [Test]
    public void KeepsAViewportOfRowsForLargeCollections()
    {
        var items = Enumerable.Range(0, 10_000).Select(i => new Item(i)).ToArray();
        int bindings = 0;
        var list = new UiVirtualList<Item, Label>(40, static () => new Label(), (_, item, index) =>
        {
            Assert.That(item.Index, Is.EqualTo(index));
            bindings++;
        });
        ((IView)list).Arrange(new Rect(0, 0, 320, 250));
        list.SetItems(items);
        Assert.That(list.RealizedCount, Is.InRange(1, 9));
        int before = bindings;
        list.Refresh();
        Assert.That(bindings, Is.EqualTo(before + list.RealizedCount));
        Assert.Throws<ArgumentException>(() => list.SetItems([items[0], items[0]]));
        Assert.That(list.Items.Count, Is.EqualTo(10_000));
    }

    [Test]
    public void CoalescesRefreshRequestedByEveryRowBinding()
    {
        int bindings = 0;
        UiVirtualList<Item, Label>? list = null;
        list = new(40, static () => new Label(), (_, _, _) =>
        {
            if (++bindings > 4) throw new InvalidOperationException("Recursive rebinding did not converge.");
            list!.Refresh();
        });
        ((IView)list).Arrange(new Rect(0, 0, 320, 250));
        list.SetItems([new(0), new(1)]);
        Assert.That(bindings, Is.EqualTo(4));
        Assert.That(list.RealizedCount, Is.EqualTo(2));
    }

    [Test]
    public void AppliesReentrantModelReplacementBeforeReturning()
    {
        var first = new Item(0);
        var replacement = new Item(1);
        UiVirtualList<Item, Label>? list = null;
        list = new(40, static () => new Label(), (_, model, _) =>
        {
            if (model == first) list!.SetItems([replacement]);
            else list!.Refresh();
        });
        ((IView)list).Arrange(new Rect(0, 0, 320, 250));
        list.SetItems([first]);
        Assert.That(list.Items.Single(), Is.SameAs(replacement));
        Assert.That(list.RealizedCount, Is.EqualTo(1));
    }

    [Test]
    public void RelayoutWithinTheSameViewportDoesNotBindAgain()
    {
        int binds = 0;
        var list = new UiVirtualList<Item, Label>(40, static () => new Label(), (_, _, _) => binds++);
        ((IView)list).Arrange(new Rect(0, 0, 320, 241));
        list.SetItems(Enumerable.Range(0, 24).Select(i => new Item(i)).ToArray());
        int first = binds;
        ((IView)list).Arrange(new Rect(0, 0, 280, 242));
        Assert.That(binds, Is.EqualTo(first));
        list.Refresh();
        Assert.That(binds, Is.EqualTo(first + list.RealizedCount));
    }

    [Test]
    public void KeepsRealizedRowsAndReleasesOnlyReplacedBindings()
    {
        int created = 0;
        int released = 0;
        var list = new UiVirtualList<Item, Label>(40, () => { created++; return new Label(); },
            (row, item, _) => row.Text = item.Index.ToString(), _ => released++);
        ((IView)list).Arrange(new Rect(0, 0, 320, 241));
        var first = new Item(0);
        list.SetItems([first, new(1)]);
        list.SetItems([first, new(42)]);
        Assert.That(created, Is.EqualTo(2));
        Assert.That(released, Is.EqualTo(1));
        Assert.That(list.Items[1].Index, Is.EqualTo(42));
    }

    [Test]
    public void ReplacingAnIdenticalSnapshotFromBindDoesNotLoop()
    {
        var items = new[] { new Item(4) };
        int binds = 0;
        UiVirtualList<Item, Label>? list = null;
        list = new(40, static () => new Label(), (_, _, _) =>
        {
            if (++binds > 2) throw new InvalidOperationException("Identical model replacement did not converge.");
            list!.SetItems(items);
        });
        ((IView)list).Arrange(new Rect(0, 0, 320, 241));
        list.SetItems(items);
        Assert.That(binds, Is.EqualTo(2));
    }

    [Test]
    public void ReplacingLargeSnapshotsFollowsTheAnchorAndKeepsItsInRowOffset()
    {
        var list = new UiVirtualList<Item, Label>(40, static () => new Label(),
            (row, item, _) => row.Text = item.Index.ToString(), spacing: 0) { ScrollAnchorKey = item => item.Index };
        ((IView)list).Arrange(new Rect(0, 0, 320, 160));
        list.SetItems(Enumerable.Range(0, 100_000).Select(i => new Item(i)).ToArray());
        ((IScrollView)list).VerticalOffset = 410;
        list.SetItems(Enumerable.Range(-2, 100_002).Select(i => new Item(i)).ToArray());
        Assert.That(list.ScrollY, Is.EqualTo(490));
        Assert.That(list.Items[(int)(list.ScrollY / 40)].Index, Is.EqualTo(10));
        Assert.That(list.RealizedCount, Is.LessThanOrEqualTo(9));
        list.SetItems(Enumerable.Range(20, 6).Select(i => new Item(i)).ToArray());
        Assert.That(list.ScrollY, Is.EqualTo(80));
        Assert.That(list.RealizedCount, Is.LessThanOrEqualTo(6));
    }

    private sealed record Item(int Index);
}
