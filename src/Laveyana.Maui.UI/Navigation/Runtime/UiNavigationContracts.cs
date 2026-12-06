using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Controls the entries retained by a navigation scope.</summary>
public enum UiNavigationMode
{
    /// <summary>Retains the active selection only.</summary>
    Selection,

    /// <summary>Pops entries when moving back.</summary>
    Stack,

    /// <summary>Retains entries on both sides of the cursor.</summary>
    History,
}

/// <summary>Determines when a request reuses an existing history entry.</summary>
public enum UiNavigationReuse
{
    /// <summary>Creates a separate entry for every navigate request.</summary>
    AlwaysNew,

    /// <summary>Reuses the current entry when its address matches.</summary>
    SingleTop,

    /// <summary>Reuses the nearest entry with a matching address.</summary>
    SingleInScope,
}

/// <summary>Determines how home interacts with the current history.</summary>
public enum UiNavigationHomePolicy
{
    /// <summary>Moves to the first home address or inserts it as the root, preserving forward navigation.</summary>
    PreserveHistory,

    /// <summary>Retains only the home entry.</summary>
    ClearHistory,

    /// <summary>Opens home as a normal navigation request.</summary>
    Navigate,
}

/// <summary>Determines where a result session is presented.</summary>
public enum UiNavigationResultMode
{
    /// <summary>Presents a temporary page above the current history cursor.</summary>
    Temporary,

    /// <summary>Creates a navigation entry for the session.</summary>
    History,
}

/// <summary>Identifies the action that requested a presentation change.</summary>
public enum UiNavigationAction
{
    /// <summary>Opens an address.</summary>
    Navigate,

    /// <summary>Replaces the current entry.</summary>
    Replace,

    /// <summary>Moves back or dismisses a temporary page.</summary>
    Back,

    /// <summary>Moves forward in history.</summary>
    Forward,

    /// <summary>Resets the scope to a new root.</summary>
    Reset,

    /// <summary>Moves back to a known address.</summary>
    BackTo,

    /// <summary>Refreshes the current presentation.</summary>
    Refresh,

    /// <summary>Opens or returns to the home entry.</summary>
    Home,

    /// <summary>Opens a page or a dialog with a result session.</summary>
    OpenForResult,
}

/// <summary>Identifies the outcome of an attempted navigation.</summary>
public enum UiNavigationStatus
{
    /// <summary>The presentation and history committed.</summary>
    Applied,

    /// <summary>The request matched the current state.</summary>
    Unchanged,

    /// <summary>This scope had no destination for the request.</summary>
    NotHandled,

    /// <summary>The active presenter declined to leave its page.</summary>
    Rejected,

    /// <summary>The request was canceled.</summary>
    Cancelled,

    /// <summary>A different request committed while this request was preparing.</summary>
    Superseded,

    /// <summary>The presenter could not prepare or apply the transition.</summary>
    Failed,
}

/// <summary>Configures a navigation scope.</summary>
public sealed class UiNavigationOptions
{
    /// <summary>Gets the history behavior.</summary>
    public UiNavigationMode Mode { get; init; } = UiNavigationMode.History;

    /// <summary>Gets the default reuse behavior for navigation.</summary>
    public UiNavigationReuse Reuse { get; init; } = UiNavigationReuse.SingleTop;

    /// <summary>Gets the default behavior of Home.</summary>
    public UiNavigationHomePolicy HomePolicy { get; init; }

    /// <summary>Gets the maximum number of history entries.</summary>
    public int HistoryLimit { get; init; } = 50;

    /// <summary>Gets the initial address used when the scope starts or resets.</summary>
    public UiPageAddress? StartPage { get; init; }

    /// <summary>Gets the optional Home address used when explicitly requested or after Back exhausts history.</summary>
    public UiPageAddress? HomePage { get; init; }
}

/// <summary>Describes a navigation entry without owning a view.</summary>
public sealed class UiNavigationEntry
{
    internal UiNavigationEntry(Guid id, UiPageAddress page, IUiPageResult? result = null) => (Id, Page, Result) = (id, page, result);

    /// <summary>Gets the stable identity of this entry within the scope.</summary>
    public Guid Id { get; }

    /// <summary>Gets the page address and identity parameters.</summary>
    public UiPageAddress Page { get; }

    /// <summary>Gets a result session of the expected type, when this page is open for a result.</summary>
    public UiPageResult<TResult>? GetResult<TResult>() => Result as UiPageResult<TResult>;

    internal IUiPageResult? Result { get; }
}

/// <summary>Describes one committed navigation revision.</summary>
public sealed class UiNavigationSnapshot
{
    internal UiNavigationSnapshot(long revision, UiNavigationEntry[] entries, int position, UiNavigationEntry? temporary = null)
    {
        Revision = revision;
        Entries = entries;
        History = Array.AsReadOnly(entries);
        Position = position;
        Temporary = temporary;
    }

    internal UiNavigationEntry[] Entries { get; }

    /// <summary>Gets the committed revision within the scope.</summary>
    public long Revision { get; }

    /// <summary>Gets the ordered history, including any forward branch.</summary>
    public IReadOnlyList<UiNavigationEntry> History { get; }

    /// <summary>Gets the zero-based history cursor, or -1 in an empty scope.</summary>
    public int Position { get; }

    /// <summary>Gets the temporary entry, when present.</summary>
    public UiNavigationEntry? Temporary { get; }

    /// <summary>Gets the presented entry.</summary>
    public UiNavigationEntry? Current => Temporary ?? (Position < 0 ? null : Entries[Position]);
}

/// <summary>Describes a completed navigation request.</summary>
/// <param name="Status">The terminal status.</param>
/// <param name="Snapshot">The committed navigation snapshot.</param>
/// <param name="Error">The error for a failed transition.</param>
public sealed record UiNavigationOutcome(UiNavigationStatus Status, UiNavigationSnapshot Snapshot, UiError? Error = null);

/// <summary>Identifies the presentation to prepare and its prior entry.</summary>
/// <param name="Action">The action that requested the transition.</param>
/// <param name="Previous">The currently presented entry.</param>
/// <param name="Next">The proposed next entry.</param>
public sealed record UiNavigationPresentation(UiNavigationAction Action, UiNavigationEntry? Previous, UiNavigationEntry? Next)
{
    /// <summary>Gets the proposed history, which becomes committed after the presenter applies the transition.</summary>
    public UiNavigationSnapshot? ProposedSnapshot { get; internal init; }
}

/// <summary>Owns the active visual presentation of one navigation scope.</summary>
public interface IUiNavigationPresenter : IAsyncDisposable
{
    /// <summary>Confirms leaving the current page outside the commit gate.</summary>
    ValueTask<bool> CanLeaveAsync(UiNavigationPresentation transition, CancellationToken cancellationToken) => ValueTask.FromResult(true);

    /// <summary>Prepares a reversible presentation without changing the displayed page.</summary>
    ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation transition, CancellationToken cancellationToken);

    /// <inheritdoc />
    ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Holds the resources for one prepared presentation change.</summary>
public interface IUiNavigationActivation : IAsyncDisposable
{
    /// <summary>Applies the prepared presentation.</summary>
    ValueTask ApplyAsync(CancellationToken cancellationToken);

    /// <summary>Restores the previous presentation when apply fails or navigation is cancelled before commit.</summary>
    ValueTask RollbackAsync();

    /// <summary>Releases preparation resources and any replaced presentation after a successful apply.</summary>
    new ValueTask DisposeAsync();
}
