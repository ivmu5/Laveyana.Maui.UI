using Laveyana.Maui.UI.Overlays;
using Laveyana.Maui.UI.Themes;

namespace Laveyana.Maui.UI.Controls;

/// <summary>Wraps a row in MAUI's swipe surface using the same actions available to context menus.</summary>
public static class UiSwipeActions
{
    /// <summary>Creates a row with actions revealed from either edge.</summary>
    /// <param name="content">An unattached row view.</param>
    /// <param name="left">Actions revealed by swiping right.</param>
    /// <param name="right">Actions revealed by swiping left.</param>
    public static SwipeView Wrap(View content, IReadOnlyList<UiOverlayAction>? left = null, IReadOnlyList<UiOverlayAction>? right = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Parent is not null) throw new ArgumentException("Swipe content already has a parent.", nameof(content));
        var leftItems = CreateItems(left, UiColorRole.Primary);
        var rightItems = CreateItems(right, UiColorRole.Button);
        return new SwipeView { Content = content, LeftItems = leftItems, RightItems = rightItems };
    }

    private static SwipeItems CreateItems(IReadOnlyList<UiOverlayAction>? actions, UiColorRole background)
    {
        var items = new SwipeItems { Mode = SwipeMode.Reveal, SwipeBehaviorOnInvoked = SwipeBehaviorOnInvoked.Close };
        if (actions is null) return items;
        foreach (var action in actions)
        {
            ArgumentNullException.ThrowIfNull(action);
            ArgumentException.ThrowIfNullOrWhiteSpace(action.Text);
            ArgumentNullException.ThrowIfNull(action.Invoke);
            var item = new SwipeItem { Text = action.Text, Command = new Command(action.Invoke) };
            item.SetDynamicResource(SwipeItem.BackgroundColorProperty, UiThemeManager.ColorKey(background));
            items.Add(item);
        }
        return items;
    }
}
