using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Notifications;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class WorkspaceWindowTests
{
    private static readonly UiWorkspaceSlot<Label> Editor = new("editor");
    private static readonly UiWorkspaceSlot<Grid> Inline = new("inline");
    private static readonly UiWorkspaceSlot<View> Modal = new("dialog");
    private static readonly UiWorkspaceSlot<View> Spectrum = new("spectrum");

    [Test]
    public void ProfilesMatchClientBoundsOrientationAndPlatformInOrder()
    {
        var definition = new UiWorkspaceBuilder()
            .View(Editor, _ => new Label())
            .Profile("tablet", new() { MinimumWidth = 836, Orientation = UiWorkspaceOrientation.Landscape, Platform = DevicePlatform.Android, Device = DeviceIdiom.Tablet },
                profile => profile.Place(new(Editor)))
            .Profile("wide", new() { MinimumWidth = 836, MaximumWidth = 1600, Orientation = UiWorkspaceOrientation.Landscape },
                profile => profile.Place(new(Editor)))
            .Fallback("compact", profile => profile.Place(new(Editor))).Build();

        Assert.That(definition.Resolve(Viewport(835, 540)).Profile, Is.EqualTo("compact"));
        Assert.That(definition.Resolve(Viewport(836, 540)).Profile, Is.EqualTo("wide"));
        Assert.That(definition.Resolve(Viewport(837, 540)).Profile, Is.EqualTo("wide"));
        Assert.That(definition.Resolve(Viewport(1600, 540)).Profile, Is.EqualTo("compact"));
        Assert.That(definition.Resolve(Viewport(837, 900)).Profile, Is.EqualTo("compact"));
        Assert.That(definition.Resolve(new(837, 540, DevicePlatform.Android, DeviceIdiom.Tablet)).Profile, Is.EqualTo("tablet"));
        Assert.That(definition.Resolve(new(837, 540, DevicePlatform.Android, DeviceIdiom.Phone)).Profile, Is.EqualTo("wide"));
        Assert.That(definition.Resolve(Viewport(500, 835), new() { Profile = "wide" }).Profile, Is.EqualTo("wide"));
        Assert.Throws<ArgumentOutOfRangeException>(() => definition.Resolve(Viewport(double.NaN, 540)));
        Assert.Throws<ArgumentException>(() => definition.Resolve(Viewport(500, 835), new() { Profile = "missing" }));
    }

    [Test]
    public void FiveZoneFallbackKeepsTheCenterAndUsesSymmetricalRailsAtTheBoundaries()
    {
        var builder = new UiWorkspaceBuilder().FiveZoneFallback("five");
        foreach (var slot in new[] { UiWorkspaceSlots.Content, UiWorkspaceSlots.Actions, UiWorkspaceSlots.Navigation,
            UiWorkspaceSlots.NotificationExit, UiWorkspaceSlots.CompactOperations, UiWorkspaceSlots.Header })
            builder.View(slot, _ => new ContentView());
        var definition = builder.Build();

        var narrow = definition.Resolve(Viewport(991, 500));
        var rails = definition.Resolve(Viewport(992, 500));
        var withoutAuxiliary = definition.Resolve(Viewport(1183, 500));
        var wide = definition.Resolve(Viewport(1184, 500));
        var portrait = definition.Resolve(Viewport(1184, 1400));

        Assert.That(Placement(narrow, UiWorkspaceSlots.Navigation).Presentation, Is.EqualTo(UiWorkspacePresentation.Collapsed));
        Assert.That(rails.Columns[3].Value, Is.EqualTo(128));
        Assert.That(Placement(withoutAuxiliary, UiWorkspaceSlots.NotificationExit).Layer, Is.EqualTo(UiWorkspaceLayer.Overlay));
        Assert.That(Placement(withoutAuxiliary, UiWorkspaceSlots.NotificationExit).HorizontalAlignment, Is.EqualTo(LayoutOptions.Start));
        Assert.That(Placement(withoutAuxiliary, UiWorkspaceSlots.CompactOperations).HorizontalAlignment, Is.EqualTo(LayoutOptions.End));
        Assert.That(wide.Columns[1].Value, Is.EqualTo(88));
        Assert.That(wide.Columns[9], Is.EqualTo(wide.Columns[1]));
        Assert.That(wide.Columns[3], Is.EqualTo(wide.Columns[7]));
        Assert.That(wide.Columns[5].Value, Is.EqualTo(720));
        Assert.That(Placement(wide, UiWorkspaceSlots.CompactOperations).Column, Is.EqualTo(9));
        Assert.That(Placement(wide, UiWorkspaceSlots.Header).ColumnSpan, Is.EqualTo(9));
        Assert.That(Placement(portrait, UiWorkspaceSlots.Actions).Presentation, Is.EqualTo(UiWorkspacePresentation.Collapsed));
    }

    [Test]
    public void RejectsOverlapsInvalidSpansAndGridCyclesBeforeCreatingViews()
    {
        int creates = 0;
        var extra = new UiWorkspaceSlot<Label>("extra");
        var builder = new UiWorkspaceBuilder()
            .View(Editor, _ => { creates++; return new Label(); })
            .View(extra, _ => { creates++; return new Label(); })
            .Fallback("overlap", profile => profile.Place(new(Editor)).Place(new(extra)));
        Assert.That(Assert.Throws<InvalidOperationException>(() => builder.Build())!.Message, Does.Contain("overlap"));

        builder = new UiWorkspaceBuilder().View(Editor, _ => new Label())
            .Fallback("invalid", profile => profile.Place(new(Editor, ColumnSpan: 2)));
        Assert.That(Assert.Throws<InvalidOperationException>(() => builder.Build())!.Message, Does.Contain("outside"));

        var other = new UiWorkspaceSlot<Grid>("other");
        builder = new UiWorkspaceBuilder().View(Inline, _ => new Grid()).View(other, _ => new Grid())
            .Fallback("cycle", profile => profile.Grid(Inline, [GridLength.Star], [GridLength.Star])
                .Grid(other, [GridLength.Star], [GridLength.Star])
                .Place(new(Inline, Parent: other, Presentation: UiWorkspacePresentation.Inline))
                .Place(new(other, Parent: Inline, Presentation: UiWorkspacePresentation.Inline)));
        Assert.That(Assert.Throws<InvalidOperationException>(() => builder.Build())!.Message, Does.Contain("cycle"));
        Assert.That(creates, Is.Zero);
    }

    [Test]
    public async Task ExplicitWindowOwnerTransfersExistingScopeAndControlsShutdownOrder()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var scope = application.CreateChild(UiScopeKind.Window);
        await using var sibling = application.CreateChild(UiScopeKind.Window);
        var marker = scope.Services.GetRequiredService<Marker>();
        var definition = new UiWorkspaceBuilder()
            .View(Editor, context => new Label { BindingContext = context.Services.GetRequiredService<Marker>() })
            .Fallback("main", profile => profile.Place(new(Editor))).Build();
        var page = new ContentPage();
        var window = new Window(page);
        var factory = new UiWorkspaceFactory(definition);
        await using var workspace = factory.AttachOwned(window, scope, new InlineDispatcher());
        Assert.That(workspace.Context.Scope, Is.SameAs(scope));
        Assert.That(workspace.Resize(Viewport(800, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.FindView(Editor)!.BindingContext, Is.SameAs(marker));
        // Explicit owner can complete app-specific work while the scope is still active.
        Assert.That(scope.Stopping.IsCancellationRequested, Is.False);
        Assert.That(page.Content, Is.SameAs(workspace.Root));
        await Task.WhenAll(workspace.DisposeAsync().AsTask(), workspace.DisposeAsync().AsTask());
        Assert.That(scope.Stopping.IsCancellationRequested, Is.True);
        Assert.That(sibling.Stopping.IsCancellationRequested, Is.False);
        Assert.That(application.Stopping.IsCancellationRequested, Is.False);
        Assert.That(page.Content, Is.Null);
    }

    [Test]
    public async Task ExplicitWindowOwnerRejectsInvalidOrClosingScopeWithoutConsumingIt()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var scope = application.CreateChild(UiScopeKind.Window);
        await using var closed = application.CreateChild(UiScopeKind.Window);
        await closed.DisposeAsync();
        var definition = new UiWorkspaceBuilder().View(Editor, _ => new Label())
            .Fallback("main", profile => profile.Place(new(Editor))).Build();
        var factory = new UiWorkspaceFactory(definition);
        var dispatcher = new InlineDispatcher();
        var occupied = new Window(new ContentPage { Content = new Label() });
        Assert.Throws<ArgumentException>(() => factory.AttachOwned(new Window(new ContentPage()), application, dispatcher));
        Assert.Throws<ArgumentException>(() => factory.AttachOwned(occupied, scope, dispatcher));
        Assert.That(scope.Stopping.IsCancellationRequested, Is.False);
        Assert.Throws<ObjectDisposedException>(() => factory.AttachOwned(new Window(new ContentPage()), closed, dispatcher));
        Assert.That(application.Stopping.IsCancellationRequested, Is.False);
        await using var workspace = factory.AttachOwned(new Window(new ContentPage()), scope, dispatcher);
        Assert.That(workspace.Context.Scope, Is.SameAs(scope));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task WindowScopeCannotBeTransferredToAnotherWorkspace(bool explicitOwner)
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var factory = new UiWorkspaceFactory(new UiWorkspaceBuilder().View(Editor, _ => new Label())
            .Fallback("main", profile => profile.Place(new(Editor))).Build());
        var dispatcher = new InlineDispatcher();
        var firstPage = new ContentPage();
        var firstWindow = new Window(firstPage);
        await using var workspace = explicitOwner
            ? factory.AttachOwned(firstWindow, application.CreateChild(UiScopeKind.Window), dispatcher)
            : factory.Attach(firstWindow, application, dispatcher);
        var scope = workspace.Context.Scope;
        var secondPage = new ContentPage();
        var secondWindow = new Window(secondPage);

        Assert.Throws<InvalidOperationException>(() => factory.AttachOwned(secondWindow, scope, dispatcher));
        Assert.That(secondPage.Content, Is.Null);

        var outlet = new ContentView();
        secondPage.Content = outlet;
        Assert.Throws<InvalidOperationException>(() => factory.AttachOwnedIn(secondWindow, scope, outlet, dispatcher));
        Assert.That(outlet.Content, Is.Null);
        Assert.That(firstPage.Content, Is.SameAs(workspace.Root));
        Assert.That(scope.Stopping.IsCancellationRequested, Is.False);
        Assert.That(workspace.Resize(Viewport(800, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
    }

    [Test]
    public async Task EmbeddedWorkspacePreservesShellAndBorrowedContentAcrossResizeAndShutdown()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var scope = application.CreateChild(UiScopeKind.Window);
        var host = new ContentView();
        var backdrop = new Label { Text = "shell" };
        var shell = new Grid { Children = { backdrop, host } };
        var page = new ContentPage { Content = shell };
        var window = new Window(page);
        var editor = new Label { Text = "retained" };
        var definition = new UiWorkspaceBuilder().View(Editor, _ => editor, ownsView: false)
            .Fallback("main", profile => profile.Place(new(Editor))).Build();
        await using var workspace = new UiWorkspaceFactory(definition).AttachOwnedIn(window, scope, host, new InlineDispatcher());
        Assert.That(page.Content, Is.SameAs(shell));
        Assert.That(host.Content, Is.SameAs(workspace.Root));
        Assert.That(workspace.Context.Scope, Is.SameAs(scope));
        Assert.That(workspace.Resize(Viewport(800, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.Resize(Viewport(400, 800)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.FindView(Editor), Is.SameAs(editor));
        await workspace.DisposeAsync();
        Assert.That(scope.Stopping.IsCancellationRequested, Is.True);
        Assert.That(host.Content, Is.Null);
        Assert.That(page.Content, Is.SameAs(shell));
        Assert.That(shell.Children, Does.Contain(backdrop));
        Assert.That(editor.Parent, Is.Null);
    }

    [Test]
    public async Task EmbeddedWorkspaceRejectsForeignAndOccupiedHostsBeforeScopeTransfer()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var scope = application.CreateChild(UiScopeKind.Window);
        var host = new ContentView { Content = new Label() };
        var page = new ContentPage { Content = host };
        var window = new Window(page);
        var factory = new UiWorkspaceFactory(new UiWorkspaceBuilder().View(Editor, _ => new Label())
            .Fallback("main", profile => profile.Place(new(Editor))).Build());
        var dispatcher = new InlineDispatcher();
        Assert.Throws<ArgumentException>(() => factory.AttachOwnedIn(window, scope, host, dispatcher));
        Assert.Throws<ArgumentException>(() => factory.AttachOwnedIn(window, scope, new ContentView(), dispatcher));
        Assert.That(scope.Stopping.IsCancellationRequested, Is.False);
        host.Content = null;
        await using var workspace = factory.AttachOwnedIn(window, scope, host, dispatcher);
        Assert.That(host.Content, Is.SameAs(workspace.Root));
    }

    [Test]
    public async Task AdoptedNotificationsKeepTheirSurfaceClockAndWorkspaceLifetime()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var scope = application.CreateChild(UiScopeKind.Window);
        await using var sibling = application.CreateChild(UiScopeKind.Window);
        var shell = new Grid();
        var outlet = new ContentView();
        var otherOutlet = new ContentView();
        shell.Children.Add(outlet);
        shell.Children.Add(otherOutlet);
        var page = new ContentPage { Content = shell };
        var window = new Window(page);
        var definition = new UiWorkspaceBuilder().View(Editor, _ => new Label())
            .Fallback("main", profile => profile.Place(new(Editor))).Build();
        var factory = new UiWorkspaceFactory(definition);
        int changes = 0, finished = 0;
        using var host = new UiNotificationHost(shell, new() { SplitNotificationFlow = true }, null, () => changes++);
        host.SetNotificationTimeouts(11, 12);
        var surfaces = shell.Children.OfType<ScrollView>().ToArray();
        host.AnimateMotion(shell, "test", 100, Easing.Linear, _ => { }, () => finished++);
        await using var workspace = factory.AttachOwnedIn(window, scope, outlet, new InlineDispatcher());
        await using var other = factory.AttachOwnedIn(window, sibling, otherOutlet, new InlineDispatcher());
        Assert.That(workspace.AdoptNotifications(host), Is.SameAs(host));
        Assert.That(workspace.AdoptNotifications(host), Is.SameAs(host));
        Assert.That(workspace.UseNotifications(), Is.SameAs(host));
        Assert.Throws<InvalidOperationException>(() => other.AdoptNotifications(host));
        Assert.That(workspace.Resize(Viewport(800, 600)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.SetPage(new UiWorkspacePageOptions().ConfigureLayout(layout => layout.CompactRailInset(80))).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(shell.Children.OfType<ScrollView>().ToArray(), Is.EqualTo(surfaces));
        Assert.That(host.PinnedNotificationSeconds, Is.EqualTo(11));
        Assert.That(host.TransientNotificationSeconds, Is.EqualTo(12));
        Assert.That(host.NeedsDisplayFrames, Is.True);
        host.AdvanceDisplayFrame(1);
        host.AdvanceDisplayFrame(1.2);
        Assert.That(finished, Is.EqualTo(1));
        Assert.That(changes, Is.EqualTo(2));
        await workspace.DisposeAsync();
        Assert.That(page.Content, Is.SameAs(shell));
        Assert.That(shell.Children.OfType<ScrollView>(), Is.Empty);
        Assert.That(otherOutlet.Content, Is.SameAs(other.Root));
        Assert.Throws<ObjectDisposedException>(() => host.ShowNotification("Closed", ""));
    }

    [Test]
    public async Task AdoptNotificationsRejectsForeignDisposedAndConflictingHosts()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        await using var scope = application.CreateChild(UiScopeKind.Window);
        var shell = new Grid();
        var outlet = new ContentView();
        shell.Children.Add(outlet);
        var window = new Window(new ContentPage { Content = shell });
        var definition = new UiWorkspaceBuilder().View(Editor, _ => new Label())
            .Fallback("main", profile => profile.Place(new(Editor))).Build();
        await using var workspace = new UiWorkspaceFactory(definition).AttachOwnedIn(window, scope, outlet, new InlineDispatcher());
        using var foreign = new UiNotificationHost(new Grid());
        using var disposed = new UiNotificationHost(shell);
        disposed.Dispose();
        Assert.Throws<ArgumentException>(() => workspace.AdoptNotifications(foreign));
        Assert.Throws<ObjectDisposedException>(() => workspace.AdoptNotifications(disposed));
        using var first = new UiNotificationHost(shell);
        using var second = new UiNotificationHost(shell);
        Assert.That(workspace.AdoptNotifications(first), Is.SameAs(first));
        Assert.Throws<InvalidOperationException>(() => workspace.AdoptNotifications(second));
        Assert.That(workspace.UseNotifications(), Is.SameAs(first));
    }

    [Test]
    public async Task ResizingReparentsExistingViewsAndPageOverridesReserveOrCollapse()
    {
        int editorCreations = 0;
        var definitions = StandardBuilder(context =>
        {
            editorCreations++;
            return new Label { BindingContext = context.Services.GetRequiredService<Marker>() };
        }).Build();
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var page = new ContentPage();
        var window = new Window(page) { Title = "Initial" };
        await using var workspace = new UiWorkspaceFactory(definitions).Attach(window, application, new InlineDispatcher());
        window.Title = "Application title";

        var compact = workspace.Resize(Viewport(835, 500));
        Assert.That(compact.Status, Is.EqualTo(UiResultStatus.Succeeded), compact.Error?.Message);
        var editor = workspace.FindView(Editor)!;
        var context = editor.BindingContext;
        editor.Text = "in progress";
        var editorFrame = Frame(editor);
        var originalParent = editorFrame.Parent;
        var header = workspace.FindView(UiWorkspaceSlots.Header)!;
        var headerFrame = Frame(header);
        var headerParent = headerFrame.Parent;

        var wide = workspace.Resize(Viewport(836, 500));
        Assert.That(wide.Status, Is.EqualTo(UiResultStatus.Succeeded), wide.Error?.Message);
        var parent = workspace.FindView(Inline)!;
        Assert.That(editor.Parent, Is.SameAs(editorFrame));
        Assert.That(editorFrame.Parent, Is.SameAs(parent));
        Assert.That(editorFrame.Parent, Is.Not.SameAs(originalParent));
        Assert.That(Grid.GetColumn(editorFrame), Is.EqualTo(1));
        Assert.That(Grid.GetColumnSpan(editorFrame), Is.EqualTo(2));
        Assert.That(editor.Text, Is.EqualTo("in progress"));
        Assert.That(editor.BindingContext, Is.SameAs(context));
        Assert.That(editorCreations, Is.EqualTo(1));
        Assert.That(window.Title, Is.EqualTo("Application title"));

        var reserve = new UiWorkspacePageOptions { Title = "Editor" }
            .SetVisibility(UiWorkspaceSlots.Header, UiWorkspaceVisibility.Reserve);
        Assert.That(workspace.SetPage(reserve).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(headerFrame.Opacity, Is.Zero);
        Assert.That(headerFrame.InputTransparent, Is.True);
        Assert.That(headerFrame.Parent, Is.SameAs(headerParent));
        Assert.That(window.Title, Is.EqualTo("Editor"));

        var collapse = new UiWorkspacePageOptions { Profile = "compact" }
            .SetVisibility(UiWorkspaceSlots.Header, UiWorkspaceVisibility.Collapse);
        Assert.That(workspace.SetPage(collapse).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(headerFrame.Parent, Is.Null);
        Assert.That(editorFrame.Parent, Is.SameAs(originalParent));
        Assert.That(window.Title, Is.EqualTo("Application title"));
        Assert.That(workspace.SetPage(null).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.FindView(UiWorkspaceSlots.Header), Is.SameAs(header));
        Assert.That(header.Opacity, Is.EqualTo(0.8));
        Assert.That(editorFrame.Parent, Is.SameAs(parent));
        Assert.That(page.Content, Is.SameAs(workspace.Root));
    }

    [Test]
    public async Task WindowsOwnIndependentViewsAndScopesAndModalInputStaysInTheTopLayer()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var config = StandardBuilder(context => new Label { BindingContext = context.Services.GetRequiredService<Marker>() }).Build();
        var factory = new UiWorkspaceFactory(config);
        var firstPage = new ContentPage();
        await using var one = factory.Attach(new Window(firstPage), application, new InlineDispatcher());
        await using var two = factory.Attach(new Window(new ContentPage()), application, new InlineDispatcher());
        Assert.That(one.Resize(Viewport(1000, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(two.Resize(Viewport(1000, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(one.FindView(Editor), Is.Not.SameAs(two.FindView(Editor)));
        Assert.That(one.FindView(Editor)!.BindingContext, Is.Not.SameAs(two.FindView(Editor)!.BindingContext));

        var contentLayer = (Grid)one.Root.Children[(int)UiWorkspaceLayer.Workspace];
        var topLayer = (Grid)one.Root.Children[(int)UiWorkspaceLayer.Modal];
        var underlay = (Grid)one.Root.Children[(int)UiWorkspaceLayer.Underlay];
        Assert.That(contentLayer.InputTransparent, Is.True);
        Assert.That(contentLayer.CascadeInputTransparent, Is.True);
        Assert.That(contentLayer.IsEnabled, Is.False);
        Assert.That(topLayer.InputTransparent, Is.False);
        Assert.That(one.SetPage(new UiWorkspacePageOptions().SetVisibility(Modal, UiWorkspaceVisibility.Collapse)).Status,
            Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(contentLayer.InputTransparent, Is.False);
        Assert.That(contentLayer.IsEnabled, Is.True);
        Assert.That(underlay.InputTransparent, Is.True);
        Assert.That(Frame(one.FindView(Spectrum)!).Parent, Is.SameAs(underlay));
        Assert.That(Frame(one.FindView(Modal)!).Parent, Is.Null);

        await one.DisposeAsync();
        Assert.That(firstPage.Content, Is.Null);
        Assert.That(one.Context.Scope.Stopping.IsCancellationRequested, Is.True);
        Assert.That(two.Context.Scope.Stopping.IsCancellationRequested, Is.False);
        Assert.That(two.FindView(Editor)!.Parent, Is.Not.Null);
    }

    [Test]
    public async Task ApplyFailureRestoresThePreviousGridAndViewParentThenAllowsRetry()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        bool throwOnce = true;
        var definition = StandardBuilder(_ => new Label { Text = "retained" }, () =>
        {
            var group = new Grid();
            group.ChildAdded += (_, _) =>
            {
                if (!throwOnce) return;
                throwOnce = false;
                throw new InvalidOperationException("layout failed");
            };
            return group;
        }).Build();
        await using var workspace = new UiWorkspaceFactory(definition)
            .Attach(new Window(new ContentPage()), application, new InlineDispatcher());
        Assert.That(workspace.Resize(Viewport(800, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var initial = workspace.CurrentLayout;
        var editor = workspace.FindView(Editor)!;
        var frame = Frame(editor);
        var root = (Grid)frame.Parent!;
        int priorRows = root.RowDefinitions.Count;

        Assert.That(workspace.Resize(Viewport(1000, 500)).Error?.Code, Is.EqualTo("workspace.layout"));
        Assert.That(workspace.CurrentLayout, Is.SameAs(initial));
        Assert.That(frame.Parent, Is.SameAs(root));
        Assert.That(root.RowDefinitions.Count, Is.EqualTo(priorRows));
        Assert.That(Grid.GetColumn(frame), Is.Zero);
        Assert.That(workspace.FindView(Inline), Is.Null);
        Assert.That(editor.Text, Is.EqualTo("retained"));

        var recovered = workspace.Resize(Viewport(1000, 500));
        Assert.That(recovered.Status, Is.EqualTo(UiResultStatus.Succeeded), recovered.Error?.Message);
        Assert.That(workspace.FindView(Editor), Is.SameAs(editor));
        Assert.That(frame.Parent, Is.SameAs(workspace.FindView(Inline)));
        Assert.That(editor.Text, Is.EqualTo("retained"));
    }

    [Test]
    public async Task ClosingFromAViewCallbackWaitsForTheCurrentApply()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var page = new ContentPage();
        UiWorkspaceWindow? workspace = null;
        Task? closing = null;
        var definition = StandardBuilder(_ =>
        {
            Assert.Throws<InvalidOperationException>(() => workspace!.DisposeAsync());
            workspace!.RequestStop();
            return new Label();
        }).Build();
        workspace = new UiWorkspaceFactory(definition).Attach(new Window(page), application, new InlineDispatcher());
        await using (workspace)
        {
            Assert.That(workspace.Resize(Viewport(800, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
            closing = workspace.DisposeAsync().AsTask();
            await closing.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.That(page.Content, Is.Null);
            Assert.That(workspace.Context.Scope.Stopping.IsCancellationRequested, Is.True);
        }
    }

    [Test]
    public async Task PageSectionsReplaceWindowSlotsAndMoveWithoutRecreatingOrRetainingInactiveViews()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var original = new Label { Text = "window" };
        var first = new Label { Text = "page one" };
        var second = new Label { Text = "page two" };
        var inline = new Grid();
        var definition = new UiWorkspaceBuilder()
            .View(Editor, _ => original)
            .Fallback("default", profile => profile.Grid([GridLength.Star], [GridLength.Star, GridLength.Star])
                .Place(new(Editor))).Build();
        await using var workspace = new UiWorkspaceFactory(definition)
            .Attach(new Window(new ContentPage()), application, new InlineDispatcher());
        Assert.That(workspace.Resize(Viewport(1200, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var permanentFrame = Frame(original);
        var firstPage = new UiWorkspacePageOptions().Section(Editor, first).Section(Inline, inline)
            .ConfigureLayout(layout =>
            {
                if (layout.Viewport.Orientation == UiWorkspaceOrientation.Portrait)
                    layout.Grid(Inline, [GridLength.Star], [GridLength.Star])
                        .Place(new(Inline, Column: 1))
                        .Place(new(Editor, Parent: Inline, Presentation: UiWorkspacePresentation.Inline));
            });
        Assert.That(workspace.SetPage(firstPage).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var firstFrame = Frame(first);
        Assert.That(permanentFrame.Parent, Is.Null);
        Assert.That(workspace.FindView(Editor), Is.SameAs(first));
        Assert.That(workspace.Resize(Viewport(500, 900)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(first.Parent, Is.SameAs(firstFrame));
        Assert.That(firstFrame.Parent, Is.SameAs(inline));
        Assert.That(workspace.SetPage(new UiWorkspacePageOptions().Section(Editor, second)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(first.Parent, Is.Null);
        Assert.That(inline.Parent, Is.Null);
        Assert.That(workspace.FindView(Editor), Is.SameAs(second));
        Assert.That(workspace.SetPage(firstPage).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(second.Parent, Is.Null);
        Assert.That(workspace.FindView(Editor), Is.SameAs(first));
        Assert.That(workspace.SetPage(null).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(first.Parent, Is.Null);
        Assert.That(workspace.FindView(Editor), Is.SameAs(original));
        Assert.That(original.Parent, Is.SameAs(permanentFrame));
    }

    [Test]
    public async Task RejectedPageSectionPlanAndPostCommitObserverFailureHaveDistinctOutcomes()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var original = new Label();
        var rejected = new Label();
        var definition = new UiWorkspaceBuilder().View(Editor, _ => original)
            .Fallback("default", profile => profile.Place(new(Editor))).Build();
        await using var workspace = new UiWorkspaceFactory(definition)
            .Attach(new Window(new ContentPage()) { Title = "original" }, application, new InlineDispatcher());
        Assert.That(workspace.Resize(Viewport(600, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var before = workspace.CurrentLayout;
        var invalid = new UiWorkspacePageOptions { Title = "bad" }.Section(Editor, rejected)
            .ConfigureLayout(layout => layout.Place(new(Editor, ColumnSpan: 2)));
        Assert.That(workspace.SetPage(invalid).Status, Is.EqualTo(UiResultStatus.Failed));
        Assert.That(workspace.CurrentLayout, Is.SameAs(before));
        Assert.That(rejected.Parent, Is.Null);
        Assert.That(workspace.FindView(Editor), Is.SameAs(original));
        Assert.That(workspace.Context.Window.Title, Is.EqualTo("original"));

        workspace.LayoutChanged += (_, _) => throw new InvalidOperationException("observer failed");
        var accepted = new UiWorkspacePageOptions { Title = "accepted" }.Section(Editor, rejected);
        Assert.That(workspace.SetPage(accepted).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.LastError?.Code, Is.EqualTo("workspace.presentation"));
        Assert.That(workspace.FindView(Editor), Is.SameAs(rejected));
        Assert.That(workspace.Context.Window.Title, Is.EqualTo("accepted"));
    }

    [Test]
    public async Task PageSectionAttachmentFailureRestoresReplacedViewAndReleasesCandidateParent()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var original = new Label();
        var candidate = new Label();
        var definition = new UiWorkspaceBuilder().View(Editor, _ => original)
            .Fallback("default", profile => profile.Place(new(Editor))).Build();
        await using var workspace = new UiWorkspaceFactory(definition)
            .Attach(new Window(new ContentPage()), application, new InlineDispatcher());
        Assert.That(workspace.Resize(Viewport(600, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        var frame = Frame(original);
        var parent = (Grid)frame.Parent!;
        var before = workspace.CurrentLayout;
        bool fail = true;
        parent.ChildAdded += (_, _) =>
        {
            if (!fail) return;
            fail = false;
            throw new InvalidOperationException("attach failed");
        };
        var options = new UiWorkspacePageOptions().Section(Editor, candidate);
        Assert.That(workspace.SetPage(options).Status, Is.EqualTo(UiResultStatus.Failed));
        Assert.That(workspace.CurrentLayout, Is.SameAs(before));
        Assert.That(frame.Parent, Is.SameAs(parent));
        Assert.That(candidate.Parent, Is.Null);
        Assert.That(workspace.SetPage(options).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.FindView(Editor), Is.SameAs(candidate));
    }

    [Test]
    public async Task ReplacingAnActivePageSectionRollsBackItsDetachedFrameAndTitleOnAttachmentFailure()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var first = new Label { Text = "first" };
        var next = new Label { Text = "next" };
        var definition = new UiWorkspaceBuilder().View(Editor, _ => new Label())
            .Fallback("default", profile => profile.Place(new(Editor))).Build();
        await using var workspace = new UiWorkspaceFactory(definition)
            .Attach(new Window(new ContentPage()) { Title = "base" }, application, new InlineDispatcher());
        Assert.That(workspace.Resize(Viewport(600, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.SetPage(new UiWorkspacePageOptions { Title = "first" }.Section(Editor, first)).Status,
            Is.EqualTo(UiResultStatus.Succeeded));
        var frame = Frame(first);
        var parent = (Grid)frame.Parent!;
        var plan = workspace.CurrentLayout;
        bool fail = true;
        parent.ChildAdded += (_, _) =>
        {
            if (!fail) return;
            fail = false;
            throw new InvalidOperationException("section attachment failed");
        };
        var page = new UiWorkspacePageOptions { Title = "next" }.Section(Editor, next);
        Assert.That(workspace.SetPage(page).Status, Is.EqualTo(UiResultStatus.Failed));
        Assert.That(workspace.CurrentLayout, Is.SameAs(plan));
        Assert.That(first.Parent, Is.SameAs(frame));
        Assert.That(frame.Parent, Is.SameAs(parent));
        Assert.That(next.Parent, Is.Null);
        Assert.That(workspace.Context.Window.Title, Is.EqualTo("first"));
        Assert.That(workspace.SetPage(page).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(first.Parent, Is.Null);
        Assert.That(workspace.SetPage(null).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.Context.Window.Title, Is.EqualTo("base"));
    }

    [Test]
    public async Task NativeTitleObserverFailureDoesNotRejectCommittedSectionsOrQueueMoreTitleWrites()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var original = new Label();
        var first = new Label();
        var second = new Label();
        var definition = new UiWorkspaceBuilder().View(Editor, _ => original)
            .Fallback("default", profile => profile.Place(new(Editor))).Build();
        await using var workspace = new UiWorkspaceFactory(definition)
            .Attach(new Window(new ContentPage()) { Title = "base" }, application, new InlineDispatcher());
        Assert.That(workspace.Resize(Viewport(600, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.SetPage(new UiWorkspacePageOptions { Title = "first" }.Section(Editor, first)).Status,
            Is.EqualTo(UiResultStatus.Succeeded));
        int titleChanges = 0;
        workspace.Context.Window.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName != nameof(Window.Title)) return;
            titleChanges++;
            throw new InvalidOperationException("title subscriber failed");
        };

        Assert.That(workspace.SetPage(new UiWorkspacePageOptions { Title = "second" }.Section(Editor, second)).Status,
            Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.FindView(Editor), Is.SameAs(second));
        Assert.That(first.Parent, Is.Null);
        Assert.That(second.Parent, Is.Not.Null);
        Assert.That(workspace.LastError?.Code, Is.EqualTo("workspace.title"));
        Assert.That(titleChanges, Is.EqualTo(1));
        Assert.That(workspace.Context.Window.Title, Is.EqualTo("second"));

        Assert.That(workspace.SetPage(null).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.FindView(Editor), Is.SameAs(original));
        Assert.That(second.Parent, Is.Null);
        Assert.That(workspace.LastError?.Code, Is.EqualTo("workspace.title"));
        Assert.That(titleChanges, Is.EqualTo(1));
        await workspace.DisposeAsync();
        Assert.That(workspace.Context.Scope.Stopping.IsCancellationRequested, Is.True);
    }

    [Test]
    public async Task RejectedFactoryBatchReleasesOwnedCandidatesButNotBorrowedOrPageViews()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var owned = new List<DisposableView>();
        var borrowed = new DisposableView();
        var pageSection = new DisposableView();
        var a = new UiWorkspaceSlot<DisposableView>("owned");
        var b = new UiWorkspaceSlot<DisposableView>("borrowed");
        var last = new UiWorkspaceSlot<View>("last");
        var pageKey = new UiWorkspaceSlot<DisposableView>("page");
        bool fail = true;
        var definition = new UiWorkspaceBuilder()
            .View(a, _ => { var view = new DisposableView(); owned.Add(view); return view; })
            .View(b, _ => borrowed, ownsView: false)
            .View(last, _ => fail ? throw new InvalidOperationException("factory failed") : new Label())
            .Fallback("default", profile => profile.Grid([GridLength.Star], [GridLength.Star, GridLength.Star, GridLength.Star, GridLength.Star])
                .Place(new(a)).Place(new(b, Column: 1)).Place(new(last, Column: 2))).Build();
        await using var workspace = new UiWorkspaceFactory(definition)
            .Attach(new Window(new ContentPage()), application, new InlineDispatcher());
        var options = new UiWorkspacePageOptions().Section(pageKey, pageSection)
            .ConfigureLayout(layout => layout.Place(new(pageKey, Column: 3)));
        Assert.That(workspace.SetPage(options).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.Resize(Viewport(800, 500)).Status, Is.EqualTo(UiResultStatus.Failed));
        Assert.That(owned.Single().Disposals, Is.EqualTo(1));
        Assert.That(owned[0].Parent, Is.Null);
        Assert.That(borrowed.Disposals, Is.Zero);
        Assert.That(pageSection.Disposals, Is.Zero);
        fail = false;
        Assert.That(workspace.Resize(Viewport(800, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(owned.Count, Is.EqualTo(2));
        await workspace.DisposeAsync();
        Assert.That(owned.Select(view => view.Disposals), Is.EqualTo(new[] { 1, 1 }));
        Assert.That(borrowed.Parent, Is.Null);
        Assert.That(pageSection.Parent, Is.Null);
        Assert.That(borrowed.Disposals, Is.Zero);
        Assert.That(pageSection.Disposals, Is.Zero);
    }

    [Test]
    public async Task WindowShutdownAttemptsEveryOwnedReleaseAndScopeEvenWhenADisposerThrows()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var a = new UiWorkspaceSlot<DisposableView>("a");
        var b = new UiWorkspaceSlot<DisposableView>("b");
        var good = new DisposableView();
        var bad = new DisposableView { Fail = true };
        var page = new ContentPage();
        var definition = new UiWorkspaceBuilder().View(a, _ => good).View(b, _ => bad)
            .Fallback("default", profile => profile.Grid([GridLength.Star], [GridLength.Star, GridLength.Star])
                .Place(new(a)).Place(new(b, Column: 1))).Build();
        var workspace = new UiWorkspaceFactory(definition).Attach(new Window(page), application, new InlineDispatcher());
        Assert.That(workspace.Resize(Viewport(800, 500)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        workspace.UseAnimations(_ => new Release(() => { }));
        var first = workspace.DisposeAsync().AsTask();
        Assert.ThrowsAsync<AggregateException>(async () => await first.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.That(workspace.DisposeAsync().AsTask(), Is.SameAs(first));
        Assert.That(good.Disposals, Is.EqualTo(1));
        Assert.That(bad.Disposals, Is.EqualTo(1));
        Assert.That(good.Parent, Is.Null);
        Assert.That(bad.Parent, Is.Null);
        Assert.That(workspace.Context.Scope.Stopping.IsCancellationRequested, Is.True);
        Assert.That(workspace.LastError?.Code, Is.EqualTo("workspace.shutdown"));
        Assert.That(page.Content, Is.Null);
        Assert.That(workspace.Root.Children, Is.Empty);
    }

    [Test]
    public async Task AsyncCandidateCleanupBlocksNewFactoryBatchAndIsJoinedBeforeScopeDisposal()
    {
        await using var services = Host();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        UiWorkspaceWindow? owner = null;
        int rejected = 0;
        var first = new AsyncView(release.Task, () =>
        {
            Assert.Throws<InvalidOperationException>(() => owner!.DisposeAsync());
            rejected++;
        });
        var slot = new UiWorkspaceSlot<AsyncView>("async");
        var last = new UiWorkspaceSlot<View>("last");
        int creates = 0;
        var definition = new UiWorkspaceBuilder()
            .View(slot, _ => { creates++; return first; })
            .View(last, _ => throw new InvalidOperationException("factory failed"))
            .Fallback("default", profile => profile.Grid([GridLength.Star], [GridLength.Star, GridLength.Star])
                .Place(new(slot)).Place(new(last, Column: 1))).Build();
        var workspace = new UiWorkspaceFactory(definition).Attach(new Window(new ContentPage()), application, new InlineDispatcher());
        owner = workspace;
        Task? shutdown = null;
        try
        {
            Assert.That(workspace.Resize(Viewport(800, 500)).Status, Is.EqualTo(UiResultStatus.Failed));
            Assert.That(first.Disposals, Is.EqualTo(1));
            Assert.That(workspace.Resize(Viewport(800, 500)).Error?.Code, Is.EqualTo("workspace.cleanup-pending"));
            Assert.That(creates, Is.EqualTo(1));
            shutdown = workspace.DisposeAsync().AsTask();
            Assert.That(shutdown.IsCompleted, Is.False);
            Assert.That(workspace.Context.Scope.Stopping.IsCancellationRequested, Is.False);
        }
        finally
        {
            release.TrySetResult();
            await (shutdown ?? workspace.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.That(first.Disposals, Is.EqualTo(1));
        Assert.That(rejected, Is.EqualTo(1));
        Assert.That(workspace.Context.Scope.Stopping.IsCancellationRequested, Is.True);
    }

    private sealed class DisposableView : ContentView, IDisposable
    {
        internal int Disposals;
        internal bool Fail;
        public void Dispose()
        {
            Disposals++;
            if (Fail) throw new InvalidOperationException("view disposal failed");
        }
    }

    private sealed class AsyncView(Task gate, Action afterGate) : ContentView, IAsyncDisposable
    {
        internal int Disposals;
        public async ValueTask DisposeAsync() { Disposals++; await gate; afterGate(); }
    }

    private sealed class Release(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    private static UiWorkspaceBuilder StandardBuilder(Func<UiWorkspaceServices, Label> editor, Func<Grid>? groupFactory = null) => new UiWorkspaceBuilder()
        .View(Editor, editor)
        .View(Inline, _ => groupFactory?.Invoke() ?? new Grid())
        .View(UiWorkspaceSlots.Header, _ => new ContentView { Opacity = 0.8 })
        .View(Modal, _ => new ContentView())
        .View(Spectrum, _ => new ContentView())
        .Profile("wide", new() { MinimumWidth = 836 }, profile => profile
            .Grid([GridLength.Auto, GridLength.Star], [GridLength.Star, GridLength.Star])
            .Grid(Inline, [GridLength.Star], [GridLength.Star, GridLength.Star, GridLength.Star])
            .Place(new(UiWorkspaceSlots.Header, ColumnSpan: 2))
            .Place(new(Inline, Row: 1, ColumnSpan: 2))
            .Place(new(Editor, Column: 1, ColumnSpan: 2, Parent: Inline, Presentation: UiWorkspacePresentation.Inline))
            .Place(new(Spectrum, RowSpan: 2, ColumnSpan: 2, Layer: UiWorkspaceLayer.Underlay))
            .Place(new(Modal, RowSpan: 2, ColumnSpan: 2, Layer: UiWorkspaceLayer.Modal, Presentation: UiWorkspacePresentation.Overlay)))
        .Fallback("compact", profile => profile
            .Grid([GridLength.Auto, GridLength.Star], [GridLength.Star])
            .Place(new(UiWorkspaceSlots.Header)).Place(new(Editor, Row: 1)));

    private static UiWorkspacePlacement Placement(UiWorkspaceLayoutPlan plan, UiWorkspaceSlot slot) =>
        plan.Placements.Single(item => ReferenceEquals(slot, item.Slot));

    private static Grid Frame(View view) => (Grid)view.Parent!;

    private static UiWorkspaceViewport Viewport(double width, double height) => new(width, height, DevicePlatform.WinUI, DeviceIdiom.Desktop);

    private static ServiceProvider Host() => new ServiceCollection().AddLaveyanaUiCore().AddScoped<Marker>().BuildServiceProvider();

    private sealed class Marker;

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback)
        {
            callback();
            return true;
        }
    }
}
