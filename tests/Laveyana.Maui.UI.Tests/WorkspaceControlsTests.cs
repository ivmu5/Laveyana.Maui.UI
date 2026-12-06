using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Design;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Themes;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class WorkspaceControlsTests
{
    [Test]
    public void ScopesApplyDistinctColorsAndTypographyToTheirControls()
    {
        var left = new Grid();
        var right = new Grid();
        var caption = Ui.Text("Library", UiTextRole.SectionTitle);
        var keepSize = Ui.Text("Count", 18, font: "Fixed Font");
        var save = Ui.Button("Save");
        left.Children.Add(caption);
        left.Children.Add(keepSize);
        right.Children.Add(save);
        using var first = new UiThemeManager();
        using var second = new UiThemeManager();
        first.AttachScope(left, new() { Mode = UiThemeMode.Light, FontFamily = "Window Font", TextScale = 1.5 });
        second.AttachScope(right, new() { Mode = UiThemeMode.Dark, DarkBackground = UiDarkBackground.Amoled });
        Assert.Multiple(() =>
        {
            Assert.That(caption.FontFamily, Is.EqualTo("Window Font"));
            Assert.That(caption.FontSize, Is.EqualTo(27));
            Assert.That(caption.FontAutoScalingEnabled, Is.True);
            Assert.That(caption.TextColor, Is.EqualTo(first.Current[UiColorRole.Text]));
            Assert.That(keepSize.FontSize, Is.EqualTo(18));
            Assert.That(keepSize.FontFamily, Is.EqualTo("Fixed Font"));
            Assert.That(save.FontSize, Is.EqualTo(12));
            Assert.That(save.BackgroundColor, Is.EqualTo(second.Current[UiColorRole.Button]));
            Assert.That(second.Current.IsAmoled, Is.True);
        });

        first.Apply(first.Settings with { TextScale = 2 });
        Assert.That(caption.FontSize, Is.EqualTo(36));
        Assert.That(save.FontSize, Is.EqualTo(12));
        Assert.Throws<ArgumentOutOfRangeException>(() => first.Apply(first.Settings with { TextScale = double.NaN }));
        Assert.That(caption.FontSize, Is.EqualTo(36));
        first.Dispose();
        Assert.That(left.Resources.MergedDictionaries, Is.Empty);
        Assert.That(right.Resources.MergedDictionaries.Count(), Is.EqualTo(1));
    }

    [Test]
    public void AFailedTabFactoryPreservesTheCurrentTabAndCanBeRetried()
    {
        var first = new Label { Text = "Library" };
        var next = new Label { Text = "Settings" };
        bool available = false;
        var tabs = new UiTabHost()
            .Tab("Library", () => first)
            .Tab("Settings", () => available ? next : throw new InvalidOperationException("Not ready"));
        Assert.That(first.Parent, Is.Not.Null);
        Assert.Throws<InvalidOperationException>(() => tabs.Select(1));
        Assert.That(tabs.SelectedIndex, Is.Zero);
        Assert.That(first.Parent, Is.Not.Null);
        available = true;
        tabs.Select(1);
        Assert.That(tabs.SelectedIndex, Is.EqualTo(1));
        Assert.That(first.Parent, Is.Null);
        Assert.That(next.Parent, Is.Not.Null);
    }

    [Test]
    public void SwipeRowUsesTheActionCaptionsAndInvokesTheChosenEdge()
    {
        var row = new ContentView();
        var selected = new List<string>();
        var swipe = UiSwipeActions.Wrap(row, [new("Queue next", () => selected.Add("next"))],
            [new("Remove", () => selected.Add("remove"))]);
        Assert.That(swipe.Content, Is.SameAs(row));
        Assert.That(swipe.LeftItems.Mode, Is.EqualTo(SwipeMode.Reveal));
        Assert.That(swipe.RightItems.SwipeBehaviorOnInvoked, Is.EqualTo(SwipeBehaviorOnInvoked.Close));
        var add = (SwipeItem)swipe.LeftItems[0];
        var remove = (SwipeItem)swipe.RightItems[0];
        Assert.That(add.Text, Is.EqualTo("Queue next"));
        Assert.That(remove.Text, Is.EqualTo("Remove"));
        remove.Command.Execute(null);
        add.Command.Execute(null);
        Assert.That(selected, Is.EqualTo(new[] { "remove", "next" }));
    }
}
