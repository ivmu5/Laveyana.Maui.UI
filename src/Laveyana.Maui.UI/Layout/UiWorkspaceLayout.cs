namespace Laveyana.Maui.UI.Layout;

/// <summary>Horizontal geometry for a centered workspace with symmetric optional side and auxiliary rails.
/// Measurements are in device-independent units and independent of the visible route or notifications.</summary>
public readonly record struct UiWorkspaceLayout
{
    private UiWorkspaceLayout(double width, double content, double rail, double auxiliary, double gap)
    {
        Width = width; ContentWidth = content; RailWidth = rail; AuxiliaryWidth = auxiliary; Gap = gap;
    }

    /// <summary>Total available width, including any unused outer space.</summary>
    public double Width { get; }
    /// <summary>Width of the centered primary content.</summary>
    public double ContentWidth { get; }
    /// <summary>Width of each navigation/action rail, or zero.</summary>
    public double RailWidth { get; }
    /// <summary>Width of each outer auxiliary rail, or zero.</summary>
    public double AuxiliaryWidth { get; }
    /// <summary>Spacing between occupied zones.</summary>
    public double Gap { get; }
    /// <summary>Whether the two contextual rails fit.</summary>
    public bool HasRails => RailWidth > 0;
    /// <summary>Whether all five zones fit.</summary>
    public bool HasAuxiliary => AuxiliaryWidth > 0;
    /// <summary>Left coordinate of the primary content.</summary>
    public double ContentX => (Width - ContentWidth) / 2;
    /// <summary>Left coordinate of the navigation rail.</summary>
    public double NavigationX => ContentX - (HasRails ? RailWidth + Gap : 0);
    /// <summary>Left coordinate of the action rail.</summary>
    public double ActionsX => ContentX + ContentWidth + (HasRails ? Gap : 0);
    /// <summary>Left coordinate of the leading auxiliary rail.</summary>
    public double LeadingX => NavigationX - (HasAuxiliary ? AuxiliaryWidth + Gap : 0);
    /// <summary>Left coordinate of the trailing auxiliary rail.</summary>
    public double TrailingX => ActionsX + RailWidth + (HasAuxiliary ? Gap : 0);
    /// <summary>Width of the central content and the two contextual rails.</summary>
    public double ContentAndRailsWidth => ContentWidth + (HasRails ? 2 * (RailWidth + Gap) : 0);
    /// <summary>Width of all reserved zones.</summary>
    public double OccupiedWidth => ContentAndRailsWidth + (HasAuxiliary ? 2 * (AuxiliaryWidth + Gap) : 0);

    /// <summary>Reserves symmetric rails only when the requested center can remain unchanged.
    /// On smaller windows the caller can offer inline controls and overlay notifications.</summary>
    public static UiWorkspaceLayout Measure(double availableWidth, double preferredContentWidth,
        double minimumRailWidth, double maximumRailWidth, double auxiliaryWidth, double gap, bool allowRails = true)
    {
        if (!double.IsFinite(availableWidth) || availableWidth <= 0 ||
            !double.IsFinite(preferredContentWidth) || preferredContentWidth <= 0 ||
            !double.IsFinite(minimumRailWidth) || minimumRailWidth <= 0 ||
            !double.IsFinite(maximumRailWidth) || maximumRailWidth < minimumRailWidth ||
            !double.IsFinite(auxiliaryWidth) || auxiliaryWidth < 0 ||
            !double.IsFinite(gap) || gap < 0) return default;

        double content = Math.Min(availableWidth, preferredContentWidth);
        double spare = (availableWidth - content) / 2;
        if (!allowRails || spare < minimumRailWidth + gap)
            return new(availableWidth, content, 0, 0, gap);
        double auxiliary = auxiliaryWidth > 0 && spare >= minimumRailWidth + 2 * gap + auxiliaryWidth
            ? auxiliaryWidth : 0;
        double rail = Math.Min(maximumRailWidth, spare - gap - (auxiliary > 0 ? auxiliary + gap : 0));
        return new(availableWidth, content, rail, auxiliary, gap);
    }
}
