namespace Laveyana.Maui.UI.Core;

/// <summary>Identifies the owner of a set of scoped UI services.</summary>
public enum UiScopeKind
{
    /// <summary>The root of one application scope tree.</summary>
    Application,

    /// <summary>A session owned by the application.</summary>
    Session,

    /// <summary>A window owned by the application or a session.</summary>
    Window,

    /// <summary>A page owned by a window.</summary>
    Page
}
