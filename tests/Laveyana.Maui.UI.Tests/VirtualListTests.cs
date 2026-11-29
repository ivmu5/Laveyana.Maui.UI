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

    private sealed record Item(int Index);
}
