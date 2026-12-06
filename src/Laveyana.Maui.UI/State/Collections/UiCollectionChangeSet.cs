using System.Collections.Specialized;

namespace Laveyana.Maui.UI.State.Collections;

/// <summary>Identifies one occurrence in a collection, including when several occurrences contain the same item.</summary>
public readonly record struct UiCollectionEntryId
{
    internal UiCollectionEntryId(Guid collection, long sequence) => (Collection, Sequence) = (collection, sequence);

    private Guid Collection { get; }

    /// <summary>Gets the sequence assigned when the entry was inserted into its collection.</summary>
    public long Sequence { get; }
}

/// <summary>Associates an item with the identity of its occurrence in a collection.</summary>
/// <param name="Id">The stable identity of the occurrence.</param>
/// <param name="Item">The item currently associated with the occurrence.</param>
public readonly record struct UiCollectionEntry<T>(UiCollectionEntryId Id, T Item);

/// <summary>Describes a change to an individual item or contiguous range.</summary>
public sealed class UiCollectionChange<T>
{
    internal UiCollectionChange(NotifyCollectionChangedAction action, int oldIndex, int newIndex,
        UiCollectionEntry<T>[] oldEntries, UiCollectionEntry<T>[] newEntries)
    {
        Action = action;
        OldIndex = oldIndex;
        NewIndex = newIndex;
        OldEntries = Array.AsReadOnly(oldEntries);
        NewEntries = ReferenceEquals(oldEntries, newEntries) ? OldEntries : Array.AsReadOnly(newEntries);
    }

    /// <summary>Gets the .NET collection action.</summary>
    public NotifyCollectionChangedAction Action { get; }

    /// <summary>Gets the index before this operation or -1 for an insertion.</summary>
    public int OldIndex { get; }

    /// <summary>Gets the index after this operation or -1 for a removal.</summary>
    public int NewIndex { get; }

    /// <summary>Gets the entries this operation replaced, moved, or removed.</summary>
    public IReadOnlyList<UiCollectionEntry<T>> OldEntries { get; }

    /// <summary>Gets the entries this operation inserted, moved, or replaced.</summary>
    public IReadOnlyList<UiCollectionEntry<T>> NewEntries { get; }
}

/// <summary>Describes one committed collection or view revision.</summary>
public sealed class UiCollectionChangeSet<T> : EventArgs
{
    internal UiCollectionChangeSet(long revision, int oldCount, int newCount, IReadOnlyList<UiCollectionChange<T>>? changes)
    {
        Revision = revision;
        OldCount = oldCount;
        NewCount = newCount;
        IsReset = changes is null;
        Changes = changes ?? [];
    }

    /// <summary>Gets the committed revision.</summary>
    public long Revision { get; }

    /// <summary>Gets the number of items before this revision.</summary>
    public int OldCount { get; }

    /// <summary>Gets the number of items after this revision.</summary>
    public int NewCount { get; }

    /// <summary>Gets whether observers should reload the current entries.</summary>
    public bool IsReset { get; }

    /// <summary>Gets the detailed operations in replay order when available.</summary>
    public IReadOnlyList<UiCollectionChange<T>> Changes { get; }
}

/// <summary>Controls the shape of the standard .NET collection event.</summary>
public enum UiCollectionNotificationMode
{
    /// <summary>Uses single-item events and Reset. Suitable for native MAUI collection controls.</summary>
    SingleItemOrReset,

    /// <summary>Also emits single range events for adapters that support them.</summary>
    Range,
}
