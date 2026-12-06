using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Identifies the lifetime of a page instance.</summary>
public enum UiPageLifecycleState
{
    /// <summary>The page scope exists and its components can be prepared.</summary>
    Created,

    /// <summary>The prepared page is being activated.</summary>
    Activating,

    /// <summary>The page is selected in its navigation scope.</summary>
    Active,

    /// <summary>The page is leaving its active presentation.</summary>
    Deactivating,

    /// <summary>The page is inactive and can resume with its retained components.</summary>
    Suspended,

    /// <summary>The page scope has been released.</summary>
    Disposed,
}

/// <summary>Controls how long an inactive page component is retained.</summary>
public enum UiPageRetention
{
    /// <summary>Release the component when the page becomes inactive.</summary>
    Transient,

    /// <summary>Retain the component while its entry belongs to the navigation history.</summary>
    KeepInHistory,

    /// <summary>Retain the component in the bounded inactive-page cache.</summary>
    Cached,

    /// <summary>Retain the component until its presenter scope closes.</summary>
    Persistent,
}

/// <summary>Declares direct component references that cannot be repaired by rebinding.</summary>
[Flags]
public enum UiPageComponentDependencies
{
    /// <summary>Components can be retained independently; binding contexts may be rebound.</summary>
    None = 0,
    /// <summary>The view model captures the state instance.</summary>
    ViewModelUsesState = 1,
    /// <summary>The view or a page section captures the view model instance.</summary>
    ViewUsesViewModel = 2,
    /// <summary>The view or a page section captures the state instance.</summary>
    ViewUsesState = 4,
}

/// <summary>Configures retention independently for page state, view model, and view.</summary>
public sealed class UiPageRetentionPolicy
{
    /// <summary>Gets the page state retention policy.</summary>
    public UiPageRetention State { get; init; } = UiPageRetention.KeepInHistory;

    /// <summary>Gets the view-model retention policy.</summary>
    public UiPageRetention ViewModel { get; init; } = UiPageRetention.KeepInHistory;

    /// <summary>Gets the view retention policy.</summary>
    public UiPageRetention View { get; init; } = UiPageRetention.Transient;
}

/// <summary>Configures the bounded inactive cache and persistent entry allowance of a presenter.</summary>
public sealed class UiPageCacheOptions
{
    /// <summary>Gets the maximum number of inactive pages with cached components.</summary>
    public int CachedPages { get; init; } = 8;

    /// <summary>Gets the maximum number of pages configured to have persistent components.</summary>
    public int PersistentPages { get; init; } = 8;
}

/// <summary>Captures lightweight page state using stable data keys.</summary>
public sealed class UiPageRestoration
{
    /// <summary>Creates a snapshot of scroll position, search, selection, and category.</summary>
    public UiPageRestoration(double scrollX = 0, double scrollY = 0, string? search = null,
        IEnumerable<string>? selection = null, string? category = null)
    {
        if (!double.IsFinite(scrollX) || scrollX < 0) throw new ArgumentOutOfRangeException(nameof(scrollX));
        if (!double.IsFinite(scrollY) || scrollY < 0) throw new ArgumentOutOfRangeException(nameof(scrollY));
        ScrollX = scrollX;
        ScrollY = scrollY;
        Search = search;
        Selection = Array.AsReadOnly(selection?.Distinct(StringComparer.Ordinal).ToArray() ?? []);
        Category = category;
    }

    /// <summary>Gets the horizontal scroll position in DIP.</summary>
    public double ScrollX { get; }

    /// <summary>Gets the vertical scroll position in DIP.</summary>
    public double ScrollY { get; }

    /// <summary>Gets the last search text.</summary>
    public string? Search { get; }

    /// <summary>Gets stable keys for selected items.</summary>
    public IReadOnlyList<string> Selection { get; }

    /// <summary>Gets the active category key.</summary>
    public string? Category { get; }
}

/// <summary>Captures and restores a page's lightweight state against its current data.</summary>
public interface IUiPageRestorationTarget
{
    /// <summary>Captures the state before leaving the page.</summary>
    UiPageRestoration CaptureRestoration();

    /// <summary>Restores the applicable state after the page is presented.</summary>
    void Restore(UiPageRestoration snapshot);
}

/// <summary>Represents visual work that can be suspended independently of page jobs.</summary>
public interface IUiPageVisualActivity : IDisposable
{
    /// <summary>Resumes work for a visible page.</summary>
    void Resume();

    /// <summary>Suspends work while its page is unavailable for rendering.</summary>
    void Suspend();
}

/// <summary>Identifies a page and its optional restoration data in a persisted session.</summary>
/// <param name="PageKey">The application's persisted route key.</param>
/// <param name="Parameters">The app-encoded parameters.</param>
/// <param name="Restoration">The lightweight restoration snapshot.</param>
public sealed record UiPersistedPage(string PageKey, string? Parameters, UiPageRestoration? Restoration);

/// <summary>Contains app-encoded history for an optional session store.</summary>
/// <param name="History">Page addresses and restoration snapshots.</param>
/// <param name="Position">The active history position.</param>
public sealed record UiPersistedPageSession(IReadOnlyList<UiPersistedPage> History, int Position);

/// <summary>Provides the optional contract for persisting page sessions across application restarts.</summary>
public interface IUiPageSessionStore
{
    /// <summary>Loads an application-encoded session.</summary>
    ValueTask<UiResult<UiPersistedPageSession?>> LoadAsync(string sessionId, CancellationToken cancellationToken);

    /// <summary>Saves an application-encoded session.</summary>
    ValueTask<UiResult<bool>> SaveAsync(string sessionId, UiPersistedPageSession session, CancellationToken cancellationToken);
}
