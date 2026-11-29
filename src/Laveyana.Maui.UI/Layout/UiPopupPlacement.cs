namespace Laveyana.Maui.UI.Layout;

/// <summary>Places an overlay inside a window, optionally flipping around the anchor to preserve visibility.</summary>
public static class UiPopupPlacement
{
    /// <summary>Anchors a menu at a point, flipping each axis independently when the opposite side has room.</summary>
    public static (double X, double Y) AtPoint(double x, double y, double width, double height,
        double menuWidth, double menuHeight, double edge, double gap) =>
        (Axis(x, 0, width, menuWidth, edge, gap), Axis(y, 0, height, menuHeight, edge, gap));

    /// <summary>Aligns a dropdown with its trigger and places it above the trigger when there is room.</summary>
    public static (double X, double Y) AtTrigger(double x, double top, double triggerHeight, double width,
        double height, double menuWidth, double menuHeight, double edge, double gap) =>
        (Clamp(x, width, menuWidth, edge), Axis(top, triggerHeight, height, menuHeight, edge, gap));

    private static double Axis(double anchor, double anchorSize, double extent, double size, double edge, double gap)
    {
        double start = anchor + anchorSize + gap;
        if (start + size > extent - edge && anchor - gap - size >= edge)
            start = anchor - gap - size;
        return Clamp(start, extent, size, edge);
    }

    private static double Clamp(double start, double extent, double size, double edge) =>
        Math.Clamp(start, edge, Math.Max(edge, extent - edge - size));
}
