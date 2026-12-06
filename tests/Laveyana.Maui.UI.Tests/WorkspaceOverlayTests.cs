using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Overlays;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Graphics;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class WorkspaceOverlayTests
{
    [Test]
    public async Task BackClosesTheTopOverlayBeforeNavigationAndKeepsModalLayersBlocked()
    {
        var anchor = new Button { Text = "Details" };
        var definition = Build(anchor);
        var dispatcher = new ImmediateDispatcher();
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var workspace = new UiWorkspaceFactory(definition).Attach(new Window(new ContentPage()), application, dispatcher);
        Assert.That(workspace.Resize(Viewport(1250, 650)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var router = new UiInputRouter(dispatcher);
        var overlays = workspace.UseOverlays(router);
        Assert.That(workspace.UseOverlays(router), Is.SameAs(overlays));
        workspace.UseNotifications();
        var contentLayer = (Grid)workspace.Root.Children[(int)UiWorkspaceLayer.Workspace];
        var notices = workspace.Root.Children.OfType<Grid>().Single(layer => layer.ZIndex == overlays.OverlayLayer.ZIndex - 1);
        int parentCalls = 0;
        using var target = router.Register(UiInputLayer.Workspace, (_, _) =>
        {
            parentCalls++;
            return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Handled));
        });

        var background = overlays.Show(new Label { Text = "Popover" }, new() { Anchor = anchor });
        var modalButton = new Button { Text = "Open menu" };
        var dialog = overlays.Show(modalButton, new() { IsModal = true, DismissOnBack = false });
        var nested = overlays.ShowMenu(modalButton, [new("Select", () => Assert.Fail("Back selected the menu action."))]);
        Assert.Multiple(() =>
        {
            Assert.That(contentLayer.IsEnabled, Is.False);
            Assert.That(notices.IsEnabled, Is.False);
            Assert.That(overlays.OverlayLayer.IsEnabled, Is.False);
            Assert.That(overlays.ModalLayer.ZIndex, Is.GreaterThan(overlays.OverlayLayer.ZIndex));
            Assert.That(workspace.Resize(Viewport(380, 720)).Status, Is.EqualTo(UiResultStatus.Succeeded));
            Assert.That(contentLayer.IsEnabled, Is.False);
        });

        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(await nested.Completion, Is.EqualTo(UiOverlayCloseReason.Back));
        Assert.That((await router.RouteAsync(new(UiInputAction.Cancel))).Status, Is.EqualTo(UiInputStatus.Cancelled));
        Assert.That((await router.RouteAsync(new(UiInputAction.Home))).Status, Is.EqualTo(UiInputStatus.Cancelled));
        Assert.That(parentCalls, Is.Zero);
        Assert.That(dialog.Close(), Is.True);
        Assert.That(dialog.Close(), Is.False);
        Assert.That(contentLayer.IsEnabled && notices.IsEnabled, Is.True);
        Assert.That((await router.RouteAsync(new(UiInputAction.Cancel))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(await background.Completion, Is.EqualTo(UiOverlayCloseReason.Back));
        await router.RouteAsync(new(UiInputAction.Back));
        Assert.That(parentCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task MenuActionDismissesBeforeRunningAndParentClosureDetachesChildren()
    {
        var anchor = new Button { Text = "Open" };
        var dispatcher = new ImmediateDispatcher();
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var workspace = new UiWorkspaceFactory(Build(anchor)).Attach(new Window(new ContentPage()), application, dispatcher);
        Assert.That(workspace.Resize(Viewport(900, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var overlays = workspace.UseOverlays(new(dispatcher));
        int selections = 0;
        var menu = overlays.ShowMenu(anchor, [new("Select", () =>
        {
            Assert.That(overlays.OverlayLayer.Children, Is.Empty);
            selections++;
        })]);
        var frame = overlays.OverlayLayer.Children.OfType<Grid>().Single();
        var border = (Border)frame.Children[0];
        var buttons = (VerticalStackLayout)((ScrollView)border.Content!).Content;
        var selected = (IButton)buttons.Children[0];
        selected.Clicked();
        selected.Clicked();
        Assert.That(await menu.Completion, Is.EqualTo(UiOverlayCloseReason.Action));
        Assert.That(selections, Is.EqualTo(1));

        var panel = new Button { Text = "Inside" };
        var parent = overlays.Show(panel, new() { IsModal = true });
        var popover = new Label { Text = "Child view" };
        var child = overlays.Show(popover, new() { Anchor = panel });
        Assert.That(parent.Close(), Is.True);
        Assert.That(await child.Completion, Is.EqualTo(UiOverlayCloseReason.ParentClosed));
        Assert.That(panel.Parent, Is.Null);
        Assert.That(popover.Parent, Is.Null);
        Assert.That(frame.Children, Is.Empty);
    }

    [Test]
    public async Task HiddenAnchorsCloseTheirOverlaysAndDisposingTheWindowReleasesTheRouter()
    {
        var anchor = new Button();
        var dispatcher = new ImmediateDispatcher();
        var router = new UiInputRouter(dispatcher);
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var workspace = new UiWorkspaceFactory(Build(anchor)).Attach(new Window(new ContentPage()), application, dispatcher);
        Assert.That(workspace.Resize(Viewport(900, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var overlays = workspace.UseOverlays(router);
        Assert.Throws<ArgumentException>(() => overlays.Show(new Label(), new() { Anchor = new Button() }));
        var anchored = overlays.Show(new Label(), new() { Anchor = anchor });
        anchor.IsVisible = false;
        Assert.That(anchored.Completion.IsCompletedSuccessfully, Is.True);
        Assert.That(await anchored.Completion, Is.EqualTo(UiOverlayCloseReason.AnchorUnavailable));
        var open = overlays.Show(new Label(), new() { IsModal = true });
        await workspace.DisposeAsync();
        Assert.That(await open.Completion, Is.EqualTo(UiOverlayCloseReason.WindowClosed));
        Assert.That(overlays.ModalLayer.Children, Is.Empty);
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.NotHandled));
    }

    [Test]
    public async Task MovingTheAnchorBetweenWorkspaceSectionsKeepsThePopoverOpen()
    {
        var anchor = new Button();
        var group = new UiWorkspaceSlot<Grid>("inline");
        var definition = new UiWorkspaceBuilder()
            .View(UiWorkspaceSlots.Content, _ => anchor).View(group, _ => new Grid())
            .Profile("wide", new() { MinimumWidth = 900 }, profile => profile
                .Grid(group, [GridLength.Star], [GridLength.Star]).Place(new(group))
                .Place(new(UiWorkspaceSlots.Content, Parent: group, Presentation: UiWorkspacePresentation.Inline)))
            .Fallback("narrow", profile => profile.Place(new(UiWorkspaceSlots.Content))).Build();
        var dispatcher = new ImmediateDispatcher();
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var workspace = new UiWorkspaceFactory(definition).Attach(new Window(new ContentPage()), application, dispatcher);
        Assert.That(workspace.Resize(Viewport(800, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var host = workspace.UseOverlays(new(dispatcher));
        var popover = host.Show(new Grid(), new() { Anchor = anchor });
        Assert.That(workspace.Resize(Viewport(950, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(anchor.Parent!.Parent, Is.SameAs(workspace.FindView(group)));
        Assert.That(popover.Completion.IsCompleted, Is.False);
        Assert.That(workspace.SetPage(new UiWorkspacePageOptions().SetVisibility(group, UiWorkspaceVisibility.Collapse)).Status,
            Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(popover.Completion.IsCompletedSuccessfully, Is.True);
        Assert.That(await popover.Completion, Is.EqualTo(UiOverlayCloseReason.AnchorUnavailable));
    }

    [Test]
    public void PlacementFlipsAtTheBottomAndFitsTheResizedViewport()
    {
        var desired = new Size(200, 100);
        Assert.That(UiOverlayPlacement.Place(new(320, 480), desired, new Rect(299, 455, 20, 20)), Is.EqualTo(new Rect(112, 347, 200, 100)));
        Assert.That(UiOverlayPlacement.Place(new(500, 300), desired, new Rect(40, 20, 32, 24)), Is.EqualTo(new Rect(40, 52, 200, 100)));
        Assert.That(UiOverlayPlacement.Place(new(160, 84), desired, null), Is.EqualTo(new Rect(8, 8, 144, 68)));
        Assert.That(UiOverlayPlacement.Place(new(12, 12), desired, new Rect(1, 1, 1, 1)), Is.EqualTo(new Rect(0, 0, 12, 12)));
    }

    [Test]
    public void AnchorBoundsFollowScrollAndRespectTheVisiblePortionOfTheAnchor()
    {
        var anchor = new Grid();
        var container = new Grid { Children = { anchor } };
        var scroll = new ScrollView { Content = container };
        var root = new Grid { Children = { scroll } };
        ((IView)scroll).Arrange(new Rect(10, 20, 100, 100));
        ((IView)container).Arrange(new Rect(0, 0, 100, 300));
        ((IView)anchor).Arrange(new Rect(30, 160, 40, 60));
        var viewport = new Size(320, 480);
        Assert.That(UiOverlayPlacement.AnchorBounds(anchor, root, viewport), Is.Null);
        ((IScrollView)scroll).VerticalOffset = 100;
        Assert.That(scroll.ScrollY, Is.EqualTo(100));
        Assert.That(UiOverlayPlacement.AnchorBounds(anchor, root, viewport), Is.EqualTo(new Rect(40, 80, 40, 40)));
        ((IScrollView)scroll).VerticalOffset = 150;
        Assert.That(UiOverlayPlacement.AnchorBounds(anchor, root, viewport), Is.EqualTo(new Rect(40, 30, 40, 60)));
    }

    private static UiWorkspaceDefinition Build(View content) => new UiWorkspaceBuilder()
        .View(UiWorkspaceSlots.Content, _ => content).FiveZoneFallback("five").Build();

    private static UiWorkspaceViewport Viewport(double width, double height) => new(width, height, DevicePlatform.WinUI, DeviceIdiom.Desktop);

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }
}
