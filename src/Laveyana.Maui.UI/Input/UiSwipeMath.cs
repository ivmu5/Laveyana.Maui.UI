namespace Laveyana.Maui.UI.Input;

/// <summary>Gesture ownership after evaluating the touch slop.</summary>
public enum UiTouchAxis
{
    /// <summary>The gesture has not moved far enough.</summary>
    Pending,
    /// <summary>A horizontal action owns the gesture.</summary>
    Horizontal,
    /// <summary>Vertical scrolling owns the gesture.</summary>
    Vertical
}

/// <summary>Shared directional classification and geometry for swipe backgrounds and icons.</summary>
public static class UiSwipeMath
{
    /// <summary>Classifies movement once a scroll or swipe exceeds the supplied threshold.</summary>
    public static UiTouchAxis Classify(double x, double y, double threshold, double horizontalBias = 1.3)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return UiTouchAxis.Vertical;
        double horizontal = Math.Abs(x), vertical = Math.Abs(y);
        if (horizontal >= Math.Max(threshold, vertical * horizontalBias)) return UiTouchAxis.Horizontal;
        return vertical >= threshold ? UiTouchAxis.Vertical : UiTouchAxis.Pending;
    }

    /// <summary>Whether a release crossed the direct-action threshold, in DIPs.</summary>
    public static bool ShouldCommit(double width, double distance) =>
        double.IsFinite(width) && double.IsFinite(distance) && width > 0 &&
        distance >= Math.Min(width * .65, Math.Max(72, width * .35));

    /// <summary>Returns translations for the clipped background, centered action icon and foreground row.</summary>
    public static (double Surface, double Icon, double Row) Offsets(double width, double distance, bool right)
    {
        width = Math.Max(0, width);
        distance = Math.Clamp(distance, 0, width);
        double remaining = width - distance;
        int sign = right ? 1 : -1;
        return (-sign * remaining, sign * remaining / 2, sign * distance);
    }
}
