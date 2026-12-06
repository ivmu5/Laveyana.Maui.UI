namespace Laveyana.Maui.UI.State.Entities;

/// <summary>Controls whether closing a store may discard unconfirmed entity tickets.</summary>
public enum UiEntityClosePolicy
{
    /// <summary>Refuses to close until every dirty ticket has been acknowledged.</summary>
    RequireClean,
    /// <summary>Explicitly discards remaining in-memory state, for example for an ephemeral store.</summary>
    Discard,
}

/// <summary>Controls entity retention, tracking and shutdown.</summary>
public sealed class UiEntityStoreOptions
{
    /// <summary>Gets the default policy for DisposeAsync. Explicit CloseAsync can override it.</summary>
    public UiEntityClosePolicy ClosePolicy { get; init; } = UiEntityClosePolicy.RequireClean;

    /// <summary>Automatically retains committed changes to generated persistent source properties.</summary>
    /// <remarks>Opt in for stores whose loader returns initialized generated models. Collections have separate revisions.</remarks>
    public bool TrackObservableChanges { get; init; }

    /// <summary>Gets the target number of strongly retained entities. Dirty entities and leases can exceed it.</summary>
    public int StrongCapacity { get; init; } = 512;

    /// <summary>Gets how long an idle entity remains in the strong cache. Use an infinite duration to disable expiry.</summary>
    public TimeSpan IdleTimeToLive { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets the minimum strong retention time since the last access, including during capacity trimming.</summary>
    public TimeSpan KeepAlive { get; init; }
}
