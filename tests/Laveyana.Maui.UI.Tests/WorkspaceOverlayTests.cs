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
        Assert.That(border.MaximumWidthRequest, Is.EqualTo(320));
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

    [TestCase(1000, 100, 14, 114)]
    [TestCase(1000, 250, 14, 264)]
    [TestCase(1000, 600, 14, 320)]
    [TestCase(160, 250, 14, 160)]
    [TestCase(1000, double.PositiveInfinity, 14, 320)]
    public void ContextMenuWidthFollowsContentWithinViewport(double available, double natural, double chrome, double expected)
    {
        Assert.That(UiOverlayPlacement.MenuWidth(available, natural, chrome, 320), Is.EqualTo(expected));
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

    [Test]
    public async Task AppearanceFailureDoesNotSkipNestedCleanupOrModalRestoration()
    {
        var root = new Grid();
        var router = new UiInputRouter(new ImmediateDispatcher());
        bool modal = false;
        int stops = 0;
        var host = new UiOverlayHost(root, router.Owner, router, value => modal = value, _ => false,
            (_, shown) => { if (!shown && ++stops == 1) throw new InvalidOperationException("animation failed"); });
        root.Children.Add(host.OverlayLayer);
        root.Children.Add(host.ModalLayer);
        var parentView = new Button();
        var childView = new Label();
        var parent = host.Show(parentView, new() { IsModal = true });
        var child = host.Show(childView, new() { Anchor = parentView, DismissOnOutsideTap = true });
        Assert.That(modal, Is.True);
        Assert.That(parent.Close(), Is.True);
        Assert.That(await parent.Completion, Is.EqualTo(UiOverlayCloseReason.Programmatic));
        Assert.That(await child.Completion, Is.EqualTo(UiOverlayCloseReason.ParentClosed));
        Assert.That(parent.CloseError?.Code, Is.EqualTo("overlay.close"));
        Assert.That(child.CloseError?.Code, Is.EqualTo("overlay.close"));
        Assert.That(stops, Is.EqualTo(2));
        Assert.That(modal, Is.False);
        Assert.That(host.OpenCount, Is.Zero);
        Assert.That(host.IsFaulted, Is.False);
        Assert.That(host.ModalLayer.Children, Is.Empty);
        Assert.That(parentView.Parent, Is.Null);
        Assert.That(childView.Parent, Is.Null);
        Assert.That(parent.Close(), Is.False);
        var next = host.Show(new Label());
        Assert.That(next.Close(), Is.True);
        Assert.That(next.CloseError, Is.Null);
        host.Dispose();
    }

    [Test]
    public async Task BackFailureDoesNotFallThroughAndRemainingModalIsReactivated()
    {
        var root = new Grid();
        var router = new UiInputRouter(new ImmediateDispatcher());
        bool fail = true, modal = false;
        int navigation = 0;
        using var fallback = router.Register(UiInputLayer.Workspace, (_, _) =>
        {
            navigation++;
            return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Handled));
        });
        var host = new UiOverlayHost(root, router.Owner, router, value => modal = value, _ => false,
            (_, shown) => { if (!shown && fail) { fail = false; throw new InvalidOperationException("appearance failed"); } });
        root.Children.Add(host.OverlayLayer);
        root.Children.Add(host.ModalLayer);
        var parent = host.Show(new Button(), new() { IsModal = true });
        var frame = host.ModalLayer.Children.OfType<Grid>().Single();
        var child = host.Show(new Label());
        Assert.That(frame.IsEnabled, Is.False);
        var result = await router.RouteAsync(new(UiInputAction.Back));
        Assert.That(result.Status, Is.EqualTo(UiInputStatus.Failed));
        Assert.That(result.Error?.Code, Is.EqualTo("overlay.close"));
        Assert.That(await child.Completion, Is.EqualTo(UiOverlayCloseReason.Back));
        Assert.That(parent.Completion.IsCompleted, Is.False);
        Assert.That(frame.IsEnabled, Is.True);
        Assert.That(frame.InputTransparent, Is.False);
        Assert.That(modal, Is.True);
        Assert.That(navigation, Is.Zero);
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(modal, Is.False);
        host.Dispose();
    }

    [Test]
    public async Task FailedModalRestorationFaultsHostAndShutdownRetriesTheModalState()
    {
        var root = new Grid();
        var router = new UiInputRouter(new ImmediateDispatcher());
        bool fail = true, modal = false;
        var host = new UiOverlayHost(root, router.Owner, router, value =>
        {
            if (!value && fail) { fail = false; throw new InvalidOperationException("modal restoration failed"); }
            modal = value;
        }, _ => false, (_, _) => { });
        root.Children.Add(host.OverlayLayer);
        root.Children.Add(host.ModalLayer);
        var session = host.Show(new Label(), new() { IsModal = true });
        Assert.That(session.Close(), Is.True);
        Assert.That(await session.Completion, Is.EqualTo(UiOverlayCloseReason.Programmatic));
        Assert.That(session.CloseError, Is.Not.Null);
        Assert.That(host.IsFaulted, Is.True);
        Assert.That(host.ModalLayer.Children, Is.Empty);
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.Failed));
        Assert.Throws<InvalidOperationException>(() => host.Show(new Label()));
        host.Dispose();
        Assert.That(modal, Is.False);
        Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.NotHandled));
    }

    [Test]
    public async Task MenuActionFailureIsReportedAfterDismissalAndDoesNotRunTwice()
    {
        var anchor = new Button();
        var dispatcher = new ImmediateDispatcher();
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var workspace = new UiWorkspaceFactory(Build(anchor)).Attach(new Window(new ContentPage()), application, dispatcher);
        Assert.That(workspace.Resize(Viewport(900, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var host = workspace.UseOverlays(new(dispatcher));
        int calls = 0;
        var session = host.ShowMenu(anchor, [new("Throw", () => { calls++; throw new InvalidOperationException("action failed"); })]);
        var frame = host.OverlayLayer.Children.OfType<Grid>().Single();
        var border = (Border)frame.Children[0];
        var selected = (IButton)((VerticalStackLayout)((ScrollView)border.Content!).Content).Children[0];
        Assert.DoesNotThrow(() => selected.Clicked());
        selected.Clicked();
        Assert.That(await session.Completion, Is.EqualTo(UiOverlayCloseReason.Action));
        Assert.That(session.CloseError, Is.Null);
        Assert.That(host.LastError?.Code, Is.EqualTo("overlay.action"));
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(host.OpenCount, Is.Zero);
    }

    [Test]
    public async Task PlacementDispatchFailureDoesNotEscapeAnchorNotificationAndCanRetry()
    {
        var root = new Grid();
        var anchor = new Button();
        root.Children.Add(anchor);
        var dispatcher = new FailingDispatcher();
        var router = new UiInputRouter(dispatcher);
        var host = new UiOverlayHost(root, dispatcher, router, _ => { }, _ => false, (_, _) => { });
        root.Children.Add(host.OverlayLayer);
        root.Children.Add(host.ModalLayer);
        var session = host.Show(new Label(), new() { Anchor = anchor });
        dispatcher.Fail = true;
        Assert.DoesNotThrow(() => anchor.IsVisible = false);
        Assert.That(host.LastError?.Code, Is.EqualTo("overlay.dispatch"));
        Assert.That(session.Completion.IsCompleted, Is.False);
        dispatcher.Fail = false;
        anchor.IsVisible = true;
        anchor.IsVisible = false;
        Assert.That(await session.Completion, Is.EqualTo(UiOverlayCloseReason.AnchorUnavailable));
        host.Dispose();
    }

    [Test]
    public void OpeningFailureRestoresPriorModalAndDoesNotOwnContentDisposal()
    {
        var root = new Grid();
        var router = new UiInputRouter(new ImmediateDispatcher());
        bool modal = false, fail = false;
        var host = new UiOverlayHost(root, router.Owner, router, value => modal = value, _ => false,
            (_, shown) => { if (shown && fail) throw new InvalidOperationException("opening failed"); });
        root.Children.Add(host.OverlayLayer);
        root.Children.Add(host.ModalLayer);
        var parent = host.Show(new Button(), new() { IsModal = true });
        var frame = host.ModalLayer.Children.OfType<Grid>().Single();
        var borrowed = new BorrowedOverlayView();
        fail = true;
        Assert.Throws<InvalidOperationException>(() => host.Show(borrowed, new() { DismissOnOutsideTap = true }));
        Assert.That(host.OpenCount, Is.EqualTo(1));
        Assert.That(host.IsFaulted, Is.False);
        Assert.That(host.LastError?.Code, Is.EqualTo("overlay.show"));
        Assert.That(parent.Completion.IsCompleted, Is.False);
        Assert.That(host.ModalLayer.Children.OfType<Grid>().Single(), Is.SameAs(frame));
        Assert.That(frame.IsEnabled, Is.True);
        Assert.That(modal, Is.True);
        Assert.That(borrowed.Parent, Is.Null);
        Assert.That(borrowed.Disposals, Is.Zero);
        host.Dispose();
        Assert.That(modal, Is.False);
    }

    private sealed class BorrowedOverlayView : ContentView, IDisposable
    {
        internal int Disposals;
        public void Dispose() => Disposals++;
    }

    private sealed class FailingDispatcher : IUiDispatcher
    {
        internal bool Fail;
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback)
        {
            if (Fail) throw new InvalidOperationException("dispatcher failed");
            callback();
            return true;
        }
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
