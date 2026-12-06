using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class WorkspaceNavigationTests
{
    [Test]
    public async Task WorkspacePresentationRestoresPreviousViewAndTitleOnApplyFailure()
    {
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var outlet = new ContentView();
        var definition = new UiWorkspaceBuilder().View(UiWorkspaceSlots.Content, _ => outlet)
            .FiveZoneFallback("normal").Build();
        var window = new Window(new ContentPage()) { Title = "Main" };
        var dispatcher = new ImmediateDispatcher();
        await using var workspace = new UiWorkspaceFactory(definition).Attach(window, application, dispatcher);
        Assert.That(workspace.Resize(new(900, 600, DevicePlatform.WinUI, DeviceIdiom.Desktop)).Status, Is.EqualTo(UiResultStatus.Succeeded));

        var track = new UiPageKey<int>("track");
        var created = new List<TrackingLabel>();
        var presenter = new UiWorkspaceNavigationPresenter(workspace, outlet, dispatcher, entry =>
        {
            int id = entry.Page.Get(track);
            var view = new TrackingLabel { Text = $"Track {id}" };
            created.Add(view);
            var options = new UiWorkspacePageOptions { Title = view.Text, Profile = id == 2 ? "unknown" : null };
            return new(view, options);
        });
        await using var navigation = new UiNavigationScope(presenter);

        var first = await navigation.NavigateAsync(track.At(1));
        Assert.That(first.Status, Is.EqualTo(UiNavigationStatus.Applied), first.Error?.Message);
        var previous = first.Snapshot;
        var current = created[0];
        var container = (Grid)outlet.Content!;
        Assert.That(container.Children.Single(), Is.SameAs(current));
        Assert.That(window.Title, Is.EqualTo("Track 1"));

        var failed = await navigation.NavigateAsync(track.At(2));
        Assert.That(failed.Status, Is.EqualTo(UiNavigationStatus.Failed));
        Assert.That(navigation.Snapshot, Is.SameAs(previous));
        Assert.That(container.Children.Single(), Is.SameAs(current));
        Assert.That(current.Disposed, Is.Zero);
        Assert.That(created[1].Disposed, Is.EqualTo(1));
        Assert.That(window.Title, Is.EqualTo("Track 1"));

        bool failAttach = true;
        container.ChildAdded += (_, _) =>
        {
            if (!failAttach) return;
            failAttach = false;
            throw new InvalidOperationException("The view could not be attached.");
        };
        failed = await navigation.NavigateAsync(track.At(3));
        Assert.That(failed.Status, Is.EqualTo(UiNavigationStatus.Failed));
        Assert.That(navigation.Snapshot, Is.SameAs(previous));
        Assert.That(container.Children.Single(), Is.SameAs(current));
        Assert.That(created[2].Disposed, Is.EqualTo(1));
        Assert.That(window.Title, Is.EqualTo("Track 1"));

        Assert.That((await navigation.NavigateAsync(track.At(3))).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(container.Children.Single(), Is.SameAs(created[3]));
        Assert.That(window.Title, Is.EqualTo("Track 3"));
        Assert.That(current.Disposed, Is.EqualTo(1));
        await navigation.DisposeAsync();
        Assert.That(created[3].Disposed, Is.EqualTo(1));
        Assert.That(outlet.Content, Is.Null);
        Assert.That(window.Title, Is.EqualTo("Main"));
    }

    [Test]
    public async Task SimplePresenterDisposesDetachedSectionsAndKeepsCurrentSectionOnRejectedTransition()
    {
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var outlet = new ContentView();
        var section = new UiWorkspaceSlot<TrackingLabel>("page.tools");
        var definition = new UiWorkspaceBuilder().View(UiWorkspaceSlots.Content, _ => outlet)
            .FiveZoneFallback("normal").Build();
        var dispatcher = new ImmediateDispatcher();
        await using var workspace = new UiWorkspaceFactory(definition)
            .Attach(new Window(new ContentPage()), application, dispatcher);
        Assert.That(workspace.Resize(new(900, 600, DevicePlatform.WinUI, DeviceIdiom.Desktop)).Status,
            Is.EqualTo(UiResultStatus.Succeeded));
        var route = new UiPageKey<int>("section");
        var sections = new List<TrackingLabel>();
        var presenter = new UiWorkspaceNavigationPresenter(workspace, outlet, dispatcher, entry =>
        {
            var tools = new TrackingLabel();
            sections.Add(tools);
            return new(new TrackingLabel(), new UiWorkspacePageOptions
            {
                Profile = entry.Page.Get(route) == 2 ? "missing" : null
            }.Section(section, tools).ConfigureLayout(layout =>
                layout.Place(new(section, Layer: UiWorkspaceLayer.Overlay, Presentation: UiWorkspacePresentation.Overlay))));
        });
        await using var navigation = new UiNavigationScope(presenter);
        Assert.That((await navigation.NavigateAsync(route.At(1))).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That((await navigation.NavigateAsync(route.At(2))).Status, Is.EqualTo(UiNavigationStatus.Failed));
        Assert.That(workspace.FindView(section), Is.SameAs(sections[0]));
        Assert.That(sections[0].Disposed, Is.Zero);
        Assert.That(sections[1].Disposed, Is.EqualTo(1));
        Assert.That((await navigation.NavigateAsync(route.At(3))).Status, Is.EqualTo(UiNavigationStatus.Applied));
        Assert.That(sections[0].Parent, Is.Null);
        Assert.That(sections[0].Disposed, Is.EqualTo(1));
        await navigation.DisposeAsync();
        Assert.That(sections.Select(item => item.Disposed), Is.All.EqualTo(1));
    }

    private sealed class TrackingLabel : Label, IDisposable
    {
        public int Disposed { get; private set; }

        public void Dispose() => Disposed++;
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }
}
