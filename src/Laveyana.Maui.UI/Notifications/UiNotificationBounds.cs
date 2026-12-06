namespace Laveyana.Maui.UI.Notifications;

internal readonly record struct UiNotificationBounds(double CardWidth, double CardHeight, double CardRightInset,
    double RailWidth, double RailHeight, double RailRightInset, bool SeparateVertically)
{
    internal static UiNotificationBounds Measure(double width, double height, double top, double railInset, bool bothVisible, double maximumCardWidth)
    {
        const double edge = 12, gap = 8;
        double railWidth = Math.Clamp(width - 2 * edge, 1, 64);
        double right = Math.Min(railInset, Math.Max(0, width - railWidth));
        bool separate = width - right - railWidth - gap - edge < 300;
        if (separate) right = Math.Min(edge, Math.Max(0, width - railWidth));
        double cardInset = bothVisible && !separate ? right + railWidth + gap : edge;
        double availableHeight = Math.Max(1, height - top - 16);
        double railHeight = separate ? Math.Clamp((availableHeight - gap) / 2, 1, 128) : availableHeight;
        double cardHeight = bothVisible && separate ? Math.Max(1, availableHeight - railHeight - gap) : availableHeight;
        return new(Math.Min(maximumCardWidth, Math.Max(1, width - edge - cardInset)), cardHeight, cardInset,
            railWidth, railHeight, right, separate);
    }
}
