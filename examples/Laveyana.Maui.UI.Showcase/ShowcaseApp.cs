using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Android.Display;
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Layout;
using Laveyana.Maui.UI.Notifications;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Laveyana.Maui.UI.Showcase;

public sealed class ShowcaseApp : Application
{
    private readonly UiScope _application;
    private readonly ShowcaseState _state = new();

    public ShowcaseApp(UiScopeFactory scopes) => _application = scopes.CreateApplication();

    protected override Window CreateWindow(IActivationState? activationState) => new(new ShowcasePage(OpenWorkspace));

    private void OpenWorkspace()
    {
        var scenario = new WorkspaceScenario(_application, _state, OpenWorkspace);
        try { OpenWindow(scenario.Window); }
        catch
        {
            _ = scenario.CloseAsync();
            throw;
        }
    }
}

internal sealed class ShowcasePage : ContentPage
{
    private readonly Label _status = new();
    private readonly UiVirtualList<Row, Label> _items;
    private readonly UiNotificationHost _notices;
    private UiFrameScheduler? _scheduler;
    private readonly Label _displayStats = new();
    private int _mainUpdates, _secondaryUpdates;

    public ShowcasePage(Action openWorkspace)
    {
        Title = "Laveyana UI Showcase";
        _items = new(36, static () => new Label { VerticalTextAlignment = TextAlignment.Center },
            static (label, row, _) => label.Text = row.Title);
        var root = new Grid
        {
            Padding = 12,
            RowSpacing = 8,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)
            }
        };
        _notices = new(root);
        var amount = new Picker { Title = "Collection size", ItemsSource = new[] { 100, 1000, 10_000, 50_000 }, SelectedIndex = 0 };
        amount.SelectedIndexChanged += (_, _) => ReplaceRows(amount.SelectedItem is int count ? count : 100);
        var notice = new Button { Text = "Show progress" };
        notice.Clicked += (_, _) =>
        {
            var pending = _notices.ShowNotification("Showcase", "Preparing data", running: true);
            pending.Update("Data processed", progress: .8);
            pending.Complete("Showcase", "Done", retain: true);
        };
        var pickerButton = new Button { Text = "Color picker" };
        var colors = new UiColorPicker { IsVisible = false };
        colors.ColorChanged += (_, color) => _displayStats.TextColor = color;
        pickerButton.Clicked += (_, _) => colors.IsVisible = !colors.IsVisible;
        var buttons = new HorizontalStackLayout { Spacing = 4, Children = { amount, notice, pickerButton } };
        var workspace = new Button { Text = "Workspace" };
        workspace.Clicked += (_, _) =>
        {
            try { openWorkspace(); }
            catch (Exception failure) { _status.Text = failure.Message; }
        };
        buttons.Children.Add(workspace);
        var toolbar = new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = buttons };
        root.Add(toolbar, 0, 0);
        root.Add(new VerticalStackLayout { Children = { _status, _displayStats } }, 0, 1);
        root.Add(colors, 0, 2);
        root.Add(_items, 0, 3);
        _items.Scrolled += (_, _) => UpdateCounts();
        Loaded += (_, _) => StartFrames();
        Unloaded += (_, _) => { _scheduler?.Dispose(); _scheduler = null; _notices.ClearNotifications(); };
        Content = root;
        ReplaceRows(100);
    }

    private void ReplaceRows(int count)
    {
        _items.SetItems(Enumerable.Range(1, count).Select(i => new Row($"Document {i:N0}")).ToArray());
        UpdateCounts();
    }

    private void UpdateCounts() => _status.Text = $"{_items.Items.Count:N0} rows. {_items.RealizedCount} attached.";

    private void StartFrames()
    {
        if (_scheduler is not null) return;
        _mainUpdates = _secondaryUpdates = 0;
        _scheduler = new(tick => UiAndroidFrameLoop.Start(tick) ?? throw new InvalidOperationException("No Android display source."));
        _scheduler.Subscribe(_ =>
        {
            if (++_mainUpdates % 30 == 0)
                _displayStats.Text = $"{_mainUpdates} updates at 30 FPS limit. {_secondaryUpdates} at 60.";
        }, 30);
        _scheduler.Subscribe(_ => _secondaryUpdates++, 60);
    }

    private sealed record Row(string Title);
}
