using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State.Persistence;

/// <summary>Contains a stored entity and the revision represented by its immutable payload.</summary>
/// <param name="Revision">The stored revision.</param>
/// <param name="Snapshot">The stored payload.</param>
public sealed record UiStoredEntity<TSnapshot>(long Revision, TSnapshot Snapshot);

/// <summary>Identifies one immutable write and the dirty ticket it can acknowledge.</summary>
/// <param name="Key">The entity key.</param>
/// <param name="Revision">The revision represented by the payload.</param>
/// <param name="DirtyTicket">The entity store's ticket for this write.</param>
/// <param name="Snapshot">The immutable payload captured on the owning context.</param>
public sealed record UiEntityWrite<TKey, TSnapshot>(TKey Key, long Revision, long DirtyTicket, TSnapshot Snapshot) where TKey : notnull;

/// <summary>Confirms a write that the provider has committed.</summary>
/// <param name="Key">The entity key.</param>
/// <param name="Revision">The revision that the provider committed.</param>
/// <param name="DirtyTicket">The confirmed store ticket.</param>
public sealed record UiEntitySaveAck<TKey>(TKey Key, long Revision, long DirtyTicket) where TKey : notnull;

/// <summary>Identifies a deletion and the revision that the caller expects to delete.</summary>
/// <param name="Key">The entity key.</param>
/// <param name="ExpectedRevision">The expected revision of the stored data.</param>
public sealed record UiEntityDelete<TKey>(TKey Key, long ExpectedRevision) where TKey : notnull;

/// <summary>Provides the load, save, and delete contracts for entity snapshots.</summary>
/// <remarks>Only return acknowledgements for writes confirmed by storage. Omitted writes remain queued.</remarks>
public interface IUiEntityPersistenceProvider<TKey, TSnapshot> where TKey : notnull
{
    /// <summary>Loads the stored snapshot or returns a successful null result for a missing entity.</summary>
    ValueTask<UiResult<UiStoredEntity<TSnapshot>?>> LoadAsync(TKey key, CancellationToken cancellationToken);

    /// <summary>Saves a batch and returns confirmations for the writes that were committed.</summary>
    ValueTask<UiResult<IReadOnlyList<UiEntitySaveAck<TKey>>>> SaveAsync(
        IReadOnlyList<UiEntityWrite<TKey, TSnapshot>> writes, CancellationToken cancellationToken);

    /// <summary>Deletes an entity at the expected stored revision and returns the confirmed deletion revision.</summary>
    ValueTask<UiResult<long>> DeleteAsync(UiEntityDelete<TKey> deletion, CancellationToken cancellationToken);
}

/// <summary>Identifies an entity revision available from a synchronization source.</summary>
/// <param name="Key">The entity key.</param>
/// <param name="Revision">The source's revision.</param>
/// <param name="Entity">The current stored state, or null for a deletion.</param>
public sealed record UiEntitySyncChange<TKey, TSnapshot>(TKey Key, string Revision, UiStoredEntity<TSnapshot>? Entity) where TKey : notnull;

/// <summary>Contains a page of incoming changes and the cursor to resume from.</summary>
/// <param name="Changes">The changes at the source.</param>
/// <param name="NextCursor">The opaque cursor to use for a subsequent read.</param>
public sealed record UiEntitySyncPage<TKey, TSnapshot>(IReadOnlyList<UiEntitySyncChange<TKey, TSnapshot>> Changes, string? NextCursor) where TKey : notnull;

/// <summary>Confirms a deletion at a revision assigned by the synchronization source.</summary>
/// <param name="Key">The deleted entity key.</param>
/// <param name="Revision">The source's confirmed deletion revision.</param>
public sealed record UiEntitySyncDeletion<TKey>(TKey Key, string Revision) where TKey : notnull;

/// <summary>Contains the writes and deletions confirmed by the synchronization source.</summary>
/// <param name="Saved">Acknowledged writes.</param>
/// <param name="Deleted">Acknowledged deletions.</param>
public sealed record UiEntitySyncReceipt<TKey>(IReadOnlyList<UiEntitySaveAck<TKey>> Saved,
    IReadOnlyList<UiEntitySyncDeletion<TKey>> Deleted) where TKey : notnull;

/// <summary>Provides the transport contract for exchanging snapshots with a remote source.</summary>
public interface IUiEntitySynchronizationTransport<TKey, TSnapshot> where TKey : notnull
{
    /// <summary>Reads a page of remote changes after the supplied cursor.</summary>
    ValueTask<UiResult<UiEntitySyncPage<TKey, TSnapshot>>> ReadAsync(string? cursor, CancellationToken cancellationToken);

    /// <summary>Submits local changes and returns acknowledgements from the remote source.</summary>
    ValueTask<UiResult<UiEntitySyncReceipt<TKey>>> SendAsync(
        IReadOnlyList<UiEntityWrite<TKey, TSnapshot>> writes, IReadOnlyList<UiEntityDelete<TKey>> deletions,
        CancellationToken cancellationToken);
}
