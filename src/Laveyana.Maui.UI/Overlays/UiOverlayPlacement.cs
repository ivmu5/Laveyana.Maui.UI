using Microsoft.Maui.Graphics;
using Laveyana.Maui.UI.Layout;

namespace Laveyana.Maui.UI.Overlays;

internal static class UiOverlayPlacement
{
    private const double Margin = 8;

    internal static Size Available(Size viewport) =>
        new(viewport.Width - 2 * Inset(viewport.Width), viewport.Height - 2 * Inset(viewport.Height));

    // Width includes the actual menu chrome and is bounded by the current
    // viewport. Invalid native measurements conservatively use the cap.
    internal static double MenuWidth(double available, double natural, double chrome, double maximum)
    {
        double cap = Math.Max(0, Math.Min(available, maximum));
        return double.IsFinite(natural) && natural >= 0 && double.IsFinite(chrome) && chrome >= 0
            ? Math.Min(cap, natural + chrome) : cap;
    }

    internal static Rect Place(Size viewport, Size desired, Rect? anchor)
    {
        var available = Available(viewport);
        double width = Fit(desired.Width, available.Width);
        double height = Fit(desired.Height, available.Height);
        if (anchor is not { } target) return new((viewport.Width - width) / 2, (viewport.Height - height) / 2, width, height);

        double left = Inset(viewport.Width), top = Inset(viewport.Height);
        double bottom = viewport.Height - top;
        double below = Math.Clamp(target.Bottom + Margin, top, bottom);
        double above = Math.Clamp(target.Top - Margin, top, bottom);
        double y = height <= bottom - below || bottom - below >= above - top ? below : above - height;
        return new(Math.Clamp(target.X, left, viewport.Width - left - width),
            Math.Clamp(y, top, bottom - height), width, height);
    }

    internal static bool UseBottomSheet(Size viewport, UiOverlayOptions options) =>
        options.Placement == UiOverlayPlacementMode.BottomSheet ||
        options.Placement == UiOverlayPlacementMode.AdaptiveBottomSheet &&
            viewport.Height > viewport.Width && viewport.Width < options.BottomSheetBreakpoint;

    internal static Size BottomSheetAvailable(Size viewport, double topInset) =>
        new(viewport.Width, viewport.Height - Math.Min(topInset, viewport.Height / 2));

    internal static Rect PlaceBottomSheet(Size viewport, Size desired, double topInset)
    {
        var available = BottomSheetAvailable(viewport, topInset);
        double height = Fit(desired.Height, available.Height);
        return new(0, viewport.Height - height, available.Width, height);
    }

    internal static Rect PlaceAtPoint(Size viewport, Size desired, Point point)
    {
        var available = Available(viewport);
        double width = Fit(desired.Width, available.Width);
        double height = Fit(desired.Height, available.Height);
        double left = Inset(viewport.Width), top = Inset(viewport.Height);
        // Translate into the usable rectangle so tiny viewports can use zero
        // inset on one axis without weakening the other axis' edge margin.
        double x = Math.Clamp(point.X, left, viewport.Width - left) - left;
        double y = Math.Clamp(point.Y, top, viewport.Height - top) - top;
        var (placedX, placedY) = UiPopupPlacement.AtPoint(x, y, available.Width, available.Height,
            width, height, edge: 0, gap: 4);
        return new(left + placedX, top + placedY, width, height);
    }

    internal static Rect? AnchorBounds(VisualElement anchor, VisualElement root, Size viewport)
    {
        if (ReferenceEquals(anchor, root)) return new Rect(Point.Zero, viewport);
        Rect bounds = new(anchor.X, anchor.Y, anchor.Width, anchor.Height);
        bounds = bounds.Offset(anchor.TranslationX, anchor.TranslationY);
        for (Element? parent = anchor.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, root)) return VisiblePart(bounds, new(Point.Zero, viewport));
            if (parent is not VisualElement element) continue;
            if (element is ScrollView scroll)
            {
                bounds = bounds.Offset(-scroll.ScrollX, -scroll.ScrollY);
                if (scroll.Width > 0 && scroll.Height > 0)
                {
                    if (VisiblePart(bounds, new(0, 0, scroll.Width, scroll.Height)) is not { } visible) return null;
                    bounds = visible;
                }
            }
            bounds = bounds.Offset(element.X + element.TranslationX, element.Y + element.TranslationY);
        }
        return null;
    }

    private static double Inset(double length) => length > 2 * Margin ? Margin : 0;
    private static double Fit(double desired, double available) => double.IsFinite(desired) ? Math.Clamp(desired, 0, available) : available;

    private static Rect? VisiblePart(Rect bounds, Rect clip)
    {
        var intersection = Rect.Intersect(bounds, clip);
        return intersection.Width > 0 && intersection.Height > 0 ? intersection : null;
    }
}
