using Microsoft.Maui.Controls;

namespace Laveyana.Maui.UI.Windows.Controls;

/// <summary>WinUI visual resources for the compact notification button.</summary>
public static class UiWindowsNotificationStyle
{
    /// <summary>Removes the idle WinUI button background and border while preserving focus visuals.</summary>
    public static void StyleCompactButton(Button button)
    {
        if (button.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.Button native) return;
        var transparent = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        native.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
        native.BorderBrush = transparent;
        native.Background = transparent;
        native.CornerRadius = new Microsoft.UI.Xaml.CornerRadius(12);
        foreach (string suffix in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            native.Resources["ButtonBorderBrush" + suffix] = transparent;
            native.Resources["ButtonBackground" + suffix] = transparent;
        }
        native.Resources["ButtonBorderThemeThickness"] = new Microsoft.UI.Xaml.Thickness(0);
    }
}
