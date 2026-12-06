namespace Laveyana.Maui.UI.State.Entities;

/// <summary>Controls strong retention of clean, unleased entities that can be loaded again.</summary>
public sealed class UiEntityStoreOptions
{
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
