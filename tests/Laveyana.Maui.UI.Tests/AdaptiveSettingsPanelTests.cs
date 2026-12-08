using Laveyana.Maui.UI.Settings;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class AdaptiveSettingsPanelTests
{
    private enum Section { Playback, Appearance, Diagnostics }

    [Test]
    public void HeaderAndFooterToggleTheOnlyOpenSectionAndRetainItsDraft()
    {
        int created = 0, committed = 0;
        var editor = new Entry();
        var panel = new UiSettingsPanel().UseNavigation()
            .Section(Section.Playback, "Playback", () =>
            {
                created++;
                return editor;
            }, _ => committed++)
            .Section(Section.Appearance, "Appearance", () => new Label());
        var menu = GetMenu(panel);
        var header = (Button)menu.Children[0];
        var body = (ContentView)menu.Children[1];
        var changes = new List<int>();
        panel.SectionChanged += (_, index) => changes.Add(index);

        Assert.That(created, Is.Zero);
        Assert.That(panel.SelectedSection, Is.EqualTo(-1));
        ((IButton)header).Clicked();
        editor.Text = "pending";
        Assert.That(SemanticProperties.GetDescription(header), Does.Contain("Expanded"));
        Assert.That(body.IsVisible, Is.True);

        ((IButton)header).Clicked();
        Assert.That(SemanticProperties.GetDescription(header), Does.Contain("Collapsed"));
        Assert.That(editor.Parent, Is.Null);
        ((IButton)header).Clicked();
        var footer = (Button)((VerticalStackLayout)body.Content).Children[^1];
        ((IButton)footer).Clicked();
        Assert.That(panel.SelectedSection, Is.EqualTo(-1));
        Assert.That(created, Is.EqualTo(1));
        Assert.That(committed, Is.EqualTo(2));
        Assert.That(editor.Text, Is.EqualTo("pending"));
        Assert.That(changes, Is.EqualTo(new[] { 0, -1, 0, -1 }));
    }

    [Test]
    public void WidthAndExternalRailReparentOneViewWithoutLosingItsEdits()
    {
        var editor = new Entry();
        int builds = 0, commits = 0;
        var panel = new UiSettingsPanel().UseNavigation(new() { MinimumPaneWidth = 520 })
            .Section(Section.Playback, "Playback", () => { builds++; return editor; }, _ => commits++);
        panel.UpdateNavigationMode(519);
        panel.ShowSection(Section.Playback);
        var compactOwner = editor.Parent;
        editor.Text = "draft";
        panel.UpdateNavigationMode(520);
        Assert.That(panel.IsAccordion, Is.False);
        Assert.That(editor.Parent, Is.Not.SameAs(compactOwner));
        panel.UpdateNavigationMode(310);
        Assert.That(editor.Parent, Is.SameAs(compactOwner));

        var rail = new ContentView();
        panel.SetNavigationRail(rail);
        Assert.That(panel.IsAccordion, Is.False);
        Assert.That(rail.Content, Is.InstanceOf<ScrollView>());
        panel.SetNavigationRail(null);
        Assert.That(panel.IsAccordion, Is.True);
        Assert.That(rail.Content, Is.Null);
        Assert.That(editor.Parent, Is.SameAs(compactOwner));
        Assert.That(editor.Text, Is.EqualTo("draft"));
        Assert.That(builds, Is.EqualTo(1));
        Assert.That(commits, Is.EqualTo(4));
    }

    [Test]
    public void FailedClickLeavesPreviousViewAndAnUncommittedInputInPlace()
    {
        var previous = new Entry();
        int commits = 0, failures = 0;
        bool ready = false;
        var panel = new UiSettingsPanel().UseNavigation(new() { OpenFirstSection = true })
            .Section(Section.Playback, "Playback", () => previous, _ => commits++)
            .Section(Section.Appearance, "Appearance", () => ready ? new Entry() : throw new IOException("Unavailable"));
        panel.SectionOpenFailed += (_, _) => failures++;
        var header = (IButton)GetMenu(panel).Children[2];
        previous.Text = "still editing";
        header.Clicked();
        Assert.That(failures, Is.EqualTo(1));
        Assert.That(commits, Is.Zero);
        Assert.That(previous.Parent, Is.Not.Null);
        Assert.That(previous.Text, Is.EqualTo("still editing"));
        Assert.That(panel.SelectedSection, Is.Zero);
        ready = true;
        header.Clicked();
        Assert.That(commits, Is.EqualTo(1));
        Assert.That(previous.Parent, Is.Null);
        Assert.That(panel.SelectedSection, Is.EqualTo(1));
    }

    [Test]
    public void RapidChangesRespectTheMaximumAndKeepOnlyThePreferredDetachedView()
    {
        int diagnosticsBuilds = 0, playbackBuilds = 0;
        var panel = new UiSettingsPanel().UseNavigation(new() { MaximumExpandedSections = 2, RetainedSectionCount = 1 })
            .Section(Section.Diagnostics, "Diagnostics", () => { diagnosticsBuilds++; return new Entry(); }, preferRetention: true)
            .Section(Section.Playback, "Playback", () => { playbackBuilds++; return new Entry(); })
            .Section(Section.Appearance, "Appearance", () => new Entry());
        panel.ShowSection(Section.Diagnostics);
        panel.ShowSection(Section.Playback);
        panel.ShowSection(Section.Appearance);
        var bodies = GetMenu(panel).Children.OfType<ContentView>().ToArray();
        Assert.That(bodies.Select(body => body.IsVisible), Is.EqualTo(new[] { false, true, true }));

        panel.CollapseAll();
        Assert.That(bodies.All(body => body.Content is null), Is.True);
        panel.ShowSection(Section.Diagnostics);
        panel.ShowSection(Section.Playback);
        Assert.That(diagnosticsBuilds, Is.EqualTo(1));
        Assert.That(playbackBuilds, Is.EqualTo(2));
        panel.UpdateNavigationMode(900);
        Assert.That(panel.SelectedSection, Is.EqualTo(1));
        panel.CollapseSection(Section.Playback);
        Assert.That(panel.SelectedSection, Is.EqualTo(-1));
    }

    [TestCase(184, 44, 140, 320, 44)]
    [TestCase(184, 70, 186, 320, 0)]
    [TestCase(450, 64, 140, 320, 0)]
    public void ScrollAnchorKeepsAVisibleHeaderOffsetOrReturnsToTheHiddenHeader(
        double header, double measuredHeight, double scroll, double viewport, double expected)
    {
        Assert.That(UiSettingsPanel.VisibleHeaderOffset(header, measuredHeight, scroll, viewport), Is.EqualTo(expected));
    }

    private static VerticalStackLayout GetMenu(UiSettingsPanel panel) =>
        (VerticalStackLayout)((ScrollView)((Grid)panel.Content).Children[0]).Content;
}
