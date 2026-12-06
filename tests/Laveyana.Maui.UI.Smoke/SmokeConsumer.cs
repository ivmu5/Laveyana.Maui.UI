using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Fluent;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Layout;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Overlays;
using Laveyana.Maui.UI.Scheduling;
using Laveyana.Maui.UI.Themes;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;

namespace Laveyana.Maui.UI.Smoke;

/// <summary>Гарантия возможности ссылаться на portable toolkit из платформенного MAUI-проекта.</summary>
public static class SmokeConsumer
{
    public static View Create()
    {
        var grid = Ui.Cards(3);
        grid.SetCards(new View[]
        {
            Ui.Card(Ui.Text("Laveyana", 16, UiColorRole.Accent).WithMargin(4).At(0, 0)),
            Ui.Card(Ui.Number("Порт", 1, 65535, 9000, 1, showSlider: false))
        });
        var entry = Ui.Entry("Название").WithMargin(6);
        return Ui.Stack(8, grid, entry);
    }
}


internal static class JobPanelExample
{
    public static void Report(Microsoft.Maui.Controls.Grid root)
    {
        var notifications = new global::Laveyana.Maui.UI.Notifications.UiNotificationHost(root);
        var job = notifications.ShowNotification("Document index", "Indexing local documents", running: true);
        job.Update("Reading document properties", .45);
        job.Complete("Document index", "Up to date", retain: true);
    }
}

internal static class WorkspaceExample
{
    public static MauiAppBuilder Configure(MauiAppBuilder builder) =>
        builder.UseLaveyanaWorkspace(workspace => workspace
            .View(UiWorkspaceSlots.Content, static _ => SmokeConsumer.Create())
            .View(UiWorkspaceSlots.NotificationExit, static _ => new Grid())
            .View(UiWorkspaceSlots.CompactOperations, static _ => new Grid())
            .FiveZoneFallback("five-zone"));

    public static UiWorkspaceWindow Attach(UiWorkspaceFactory factory, Window window, UiScope session) =>
        factory.Attach(window, session);

    public static UiOverlaySession ShowJobMenu(UiWorkspaceWindow workspace, UiInputRouter input, Button anchor, UiJobHandle<int> job)
    {
        var notices = workspace.UseNotifications().ObserveJobs();
        return workspace.UseOverlays(input).ShowMenu(anchor, [new UiOverlayAction("Show status", () => notices.TryTrack(job, "Import"))]);
    }

    public static UiNavigationScope Navigate(UiWorkspaceWindow workspace, ContentView outlet, IUiDispatcher owner)
    {
        var page = new UiPageDefinition(static context =>
        {
            string title = context.Entry.Page.Key.Name;
            return new(new Label { Text = title }, new UiWorkspacePageOptions { Title = title });
        }) { Retention = new() { View = UiPageRetention.Cached } };
        return new(new UiPageLifecyclePresenter(workspace, outlet, owner, _ => page), null, workspace.Context.Scope.Stopping);
    }
}
