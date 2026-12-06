using System.Diagnostics;
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Themes;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Навигация по вкладкам без привязки к конкретной предметной области.</summary>
public sealed class UiTabHost : ContentView
{
    private readonly HorizontalStackLayout _tabs = new() { Spacing = 6 };
    private readonly ScrollView _tabStrip;
    private readonly ContentView _body = new();
    private readonly List<(string Title, Func<View> Create, Button Button, View? View)> _items = [];
    private int _selected = -1;
    private bool _selecting;

    /// <summary>Индекс выбранной вкладки.</summary>
    public int SelectedIndex => _selected;
    /// <summary>Возникает после переключения вкладки.</summary>
    public event EventHandler<int>? SelectedIndexChanged;

    /// <summary>Простой хост вкладок с созданием страниц по требованию.</summary>
    public UiTabHost()
    {
        _tabStrip = new() { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _tabs };
        Content = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) },
            Children = { _tabStrip, _body }
        };
        Grid.SetRow((BindableObject)_body, 1);
    }

    /// <summary>Добавляет вкладку с отложенным созданием содержимого.</summary>
    public UiTabHost Tab(string title, Func<View> content)
    {
        VerifyIdle();
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(content);
        int index = _items.Count;
        var button = Ui.Button(title);
        button.Clicked += (_, _) => Select(index);
        _items.Add((title, content, button, null));
        _tabs.Children.Add(button);
        if (_selected < 0)
        {
            try { Select(0); }
            catch
            {
                if (_selected < 0)
                {
                    _tabs.Children.Remove(button);
                    _items.RemoveAt(index);
                }
                throw;
            }
        }
        return this;
    }

    /// <summary>Выбирает вкладку по индексу.</summary>
    public void Select(int index)
    {
        VerifyIdle();
        if (index < 0 || index >= _items.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (index == _selected) return;
        var tab = _items[index];
        _selecting = true;
        try
        {
            View content = tab.View ?? tab.Create() ?? throw new InvalidOperationException("Фабрика вкладки вернула null.");
            if (content.Parent is not null && !ReferenceEquals(content.Parent, _body))
                throw new InvalidOperationException("Содержимое вкладки уже принадлежит другому контейнеру.");
            _body.Content = content;
            _items[index] = (tab.Title, tab.Create, tab.Button, content);
            _selected = index;
        }
        finally { _selecting = false; }
        for (int i = 0; i < _items.Count; i++)
            _items[i].Button.SetDynamicResource(VisualElement.BackgroundColorProperty,
                UiThemeManager.ColorKey(i == index ? UiColorRole.Selected : UiColorRole.Button));
        if (_tabStrip.Handler is not null) _ = RevealAsync(tab.Button);
        SelectedIndexChanged?.Invoke(this, index);
    }

    private void VerifyIdle()
    {
        if (_selecting) throw new InvalidOperationException("Update tabs outside the active tab factory and attachment.");
    }

    private async Task RevealAsync(Button button)
    {
        try { await _tabStrip.ScrollToAsync(button, ScrollToPosition.MakeVisible, animated: false); }
        catch (Exception failure) { Debug.WriteLine(failure); }
    }
}
