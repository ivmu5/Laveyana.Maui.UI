namespace Laveyana.Maui.UI.Settings;

/// <summary>Placement of the section headers and their content.</summary>
public enum UiSettingsNavigationMode
{
    /// <summary>Uses the measured width to switch between the two layouts.</summary>
    Adaptive,
    /// <summary>Places a separate navigation pane beside the content.</summary>
    NavigationPane,
    /// <summary>Places expanded content directly below its section header.</summary>
    Accordion
}

/// <summary>Opt-in layout, retention and captions for a settings panel.</summary>
public sealed record UiSettingsNavigationOptions
{
    /// <summary>Determines when to use a navigation pane.</summary>
    public UiSettingsNavigationMode Mode { get; init; }
    /// <summary>Measured width in DIPs at which an adaptive panel shows both columns.</summary>
    public double MinimumPaneWidth { get; init; } = 520;
    /// <summary>Width of the inline navigation pane in DIPs.</summary>
    public double PaneWidth { get; init; } = 164;
    /// <summary>Maximum open sections in Accordion mode. The navigation pane shows one at a time.</summary>
    public int MaximumExpandedSections { get; init; } = 1;
    /// <summary>Maximum detached content views kept for reuse.</summary>
    public int RetainedSectionCount { get; init; } = 1;
    /// <summary>Whether registration of the first section also opens it.</summary>
    public bool OpenFirstSection { get; init; }
    /// <summary>Footer caption and accessible collapse action.</summary>
    public string CollapseText { get; init; } = "Collapse section";
    /// <summary>Accessible state for an expanded header.</summary>
    public string ExpandedText { get; init; } = "Expanded";
    /// <summary>Accessible state for a collapsed header.</summary>
    public string CollapsedText { get; init; } = "Collapsed";
    /// <summary>Optional button factory for headers and generated collapse actions.</summary>
    public Func<string, Button>? CreateButton { get; init; }
}
