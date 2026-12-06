using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class WorkspaceInputTests
{
    [Test]
    public async Task WorkspaceHeaderButtonsUseTheSameRouteAsNativeInput()
    {
        var owner = new ImmediateDispatcher();
        var router = new UiInputRouter(owner);
        var outlet = new ContentView();
        var header = new UiNavigationBar(router, showForward: false);
        var layout = new UiWorkspaceBuilder().View(UiWorkspaceSlots.Content, _ => outlet)
            .View(UiWorkspaceSlots.Header, _ => header).FiveZoneFallback("default").Build();
        await using var services = new ServiceCollection().AddLaveyanaUiCore().BuildServiceProvider();
        await using var application = services.GetRequiredService<UiScopeFactory>().CreateApplication();
        var window = new Window(new ContentPage());
        await using var workspace = new UiWorkspaceFactory(layout).Attach(window, application, owner);
        Assert.That(workspace.Resize(new(890, 650, DevicePlatform.WinUI, DeviceIdiom.Desktop)).Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(workspace.FindView(UiWorkspaceSlots.Header), Is.SameAs(header));
        Assert.That(header.Children.Select(button => button.GetType()), Is.EqualTo(new[] { typeof(UiBackButton), typeof(UiHomeButton) }));

        var page = new UiPageKey<int>("track");
        var definition = new UiPageDefinition(_ => new(new Label()));
        var presenter = new UiPageLifecyclePresenter(workspace, outlet, owner, _ => definition);
        var navigation = new UiNavigationScope(presenter, new() { HomePage = page.At(0), Mode = UiNavigationMode.History });
        var service = workspace.UseNavigation(navigation, router);
        Assert.That(workspace.Navigation, Is.SameAs(service));
        Assert.That(service.Input, Is.SameAs(router));
        await navigation.NavigateAsync(page.At(1));
        await navigation.NavigateAsync(page.At(2));

        var backButton = (UiBackButton)header.Children[0];
        var homeButton = (UiHomeButton)header.Children[1];
        var back = (IButton)backButton;
        back.Pressed();
        back.Released();
        Assert.That(navigation.Snapshot.Current!.Page.Get(page), Is.EqualTo(2));
        back.Clicked();
        Assert.That(backButton.LastOutcome.Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(navigation.Snapshot.Current!.Page.Get(page), Is.EqualTo(1));

        var forward = new UiForwardButton(router);
        ((IButton)forward).Clicked();
        Assert.That(navigation.Snapshot.Current!.Page.Get(page), Is.EqualTo(2));
        ((IButton)homeButton).Clicked();
        Assert.That(homeButton.LastOutcome.Status, Is.EqualTo(UiInputStatus.Handled));
        Assert.That(navigation.Snapshot.Current!.Page.Get(page), Is.Zero);
        await workspace.DisposeAsync();
        Assert.That(navigation.Snapshot.Current, Is.Null);
        Assert.That((await service.BackAsync()).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }
}
