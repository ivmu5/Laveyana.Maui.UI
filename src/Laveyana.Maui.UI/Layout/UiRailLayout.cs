namespace Laveyana.Maui.UI.Layout;

/// <summary>The available width and placement of one or two supplemental rails.</summary>
/// <param name="Width">Total measured width, including padding.</param>
/// <param name="SideWidth">Width of each occupied rail.</param>
/// <param name="HasSingleRail">Whether only one side rail is occupied.</param>
public readonly record struct UiRailLayout(double Width, double SideWidth, bool HasSingleRail = false)
{
    /// <summary>Computes a centered content layout that adds rails as width permits.</summary>
    public static UiRailLayout Measure(double width, double height, double padding, double gap, double compactWidth,
        double minimumSide, double maximumSide, double minimumContent,
        double minimumCompactSide, double minimumCompactContent, double singleRailShare = .30)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            return default;
        double minimumTwoColumn = 2 * padding + gap + minimumCompactSide + minimumCompactContent;
        if (width <= height || width < minimumTwoColumn)
            return new(Math.Min(width, compactWidth), 0);

        double total = Math.Min(width, compactWidth + 2 * gap + 2 * maximumSide);
        double minimumWide = 2 * padding + 2 * gap + 2 * minimumSide + minimumContent;
        if (total < minimumWide)
        {
            double side = Math.Clamp((total - 2 * padding - gap) * singleRailShare,
                minimumCompactSide, Math.Min(maximumSide, total - 2 * padding - gap - minimumCompactContent));
            return new(total, side, HasSingleRail: true);
        }
        return new(total, Math.Clamp((total - compactWidth - 2 * gap) / 2, minimumSide, maximumSide));
    }
}
