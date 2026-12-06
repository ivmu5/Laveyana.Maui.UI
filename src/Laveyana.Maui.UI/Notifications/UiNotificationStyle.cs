using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Design;
using Laveyana.Maui.UI.Themes;

namespace Laveyana.Maui.UI.Notifications;

/// <summary>Corner to which the notification stack is anchored.</summary>
public enum UiNotificationCorner
{
    /// <summary>Top left corner.</summary>
    TopLeft,
    /// <summary>Top right corner.</summary>
    TopRight,
    /// <summary>Bottom left corner.</summary>
    BottomLeft,
    /// <summary>Bottom right corner.</summary>
    BottomRight
}

/// <summary>Label roles exposed to a notification style factory.</summary>
public enum UiNotificationText
{
    /// <summary>Notification heading.</summary>
    Title,
    /// <summary>Notification details.</summary>
    Body,
    /// <summary>Progress caption.</summary>
    Progress
}

/// <summary>Supplies theme factories and localized text for one notification host.</summary>
public sealed class UiNotificationStyle
{
    /// <summary>Uses a separate right-hand operation rail and leftward transient dismissal.</summary>
    public bool SplitNotificationFlow { get; init; }
    /// <summary>Defines admission, terminal retention and progress drawing limits.</summary>
    public UiNotificationPolicy Policy { get; init; } = new();
    /// <summary>Accessible label for removing completed operations from the compact rail.</summary>
    public string ClearCompleted { get; init; } = "Clear completed operations";
    /// <summary>Creates a new label for the requested role.</summary>
    public Func<UiNotificationText, Label> Label { get; init; } = role => role switch
    {
        UiNotificationText.Title => Ui.Text("", UiTextRole.SectionTitle, bold: true),
        UiNotificationText.Progress => Ui.Text("", UiTextRole.Caption, UiColorRole.Accent, bold: true),
        _ => Ui.Text("", UiTextRole.Secondary)
    };
    /// <summary>Creates a new action button with the supplied caption.</summary>
    public Func<string, Button> Button { get; init; } = text => Ui.Button(text);
    /// <summary>Applies the card's application theme without replacing its content tree.</summary>
    public Action<Border, View> Card { get; init; } = (card, content) =>
    {
        card.Content = content;
        card.SetDynamicResource(Border.BackgroundColorProperty, UiThemeManager.ColorKey(UiColorRole.Card));
        card.SetDynamicResource(Border.StrokeProperty, UiThemeManager.BrushKey(UiColorRole.Border));
    };
    /// <summary>Initializes the theme of the compact expand button.</summary>
    public Action<Button>? CompactButton { get; init; }
    /// <summary>Applies platform-specific styling when the compact button receives a native handler.</summary>
    public Action<Button>? StyleNativeCompactButton { get; init; }
    /// <summary>Text for the dismiss button.</summary>
    public string Dismiss { get; init; } = "Dismiss";
    /// <summary>Accessible name for the collapse-to-icon action.</summary>
    public string Minimize { get; init; } = "Minimize to icon";
    /// <summary>Accessible name appended to the compact notification.</summary>
    public string Expand { get; init; } = "Expand";
    /// <summary>Accessible name for expanding the card body.</summary>
    public string ExpandDetails { get; init; } = "Expand notification";
    /// <summary>Accessible name for collapsing the card body.</summary>
    public string CollapseDetails { get; init; } = "Collapse notification";
}
