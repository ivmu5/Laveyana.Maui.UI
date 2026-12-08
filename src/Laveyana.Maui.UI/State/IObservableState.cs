using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State;

/// <summary>Exposes observable state and its committed revisions.</summary>
/// <remarks>Library-provided PropertyChanged subscriptions can be added and removed from any thread.
/// Notifications and state mutations still belong to the owning context. Custom publisher implementations
/// must provide their own safe event accessors.</remarks>
public interface IObservableState : INotifyPropertyChanged
{
    /// <summary>Gets the revision of the last committed change set.</summary>
    long Revision { get; }

    /// <summary>Gets a consistent snapshot of the last committed values.</summary>
    UiStateSnapshot CaptureSnapshot();

    /// <summary>Batches changes until the outermost update is disposed on the owning context.</summary>
    IDisposable BeginUpdate();

    /// <summary>Subscribes to committed change sets. Keep the handle alive while receiving events.</summary>
    /// <param name="observer">The observer called on the owning context.</param>
    /// <param name="pendingCapacity">The number of change sets to buffer before invalidation.</param>
    IUiStateSubscription Subscribe(Action<UiStateChangeSet> observer, int pendingCapacity = 32);
}

/// <summary>Controls the delivery of changes to one observer.</summary>
/// <remarks>Suspend, Resume and Dispose are operations on the owning context, unlike standard event accessors.</remarks>
public interface IUiStateSubscription : IDisposable
{
    /// <summary>Buffers changes for this observer until delivery resumes.</summary>
    void Suspend();

    /// <summary>Delivers the buffered changes or a current snapshot after invalidation.</summary>
    void Resume();
}

/// <summary>Holds the typed values from one committed revision.</summary>
public sealed class UiStateSnapshot
{
    internal UiStateSnapshot(long revision, ImmutableDictionary<object, object?> values) => (Revision, Values) = (revision, values);

    internal ImmutableDictionary<object, object?> Values { get; }

    /// <summary>Gets the revision represented by the snapshot.</summary>
    public long Revision { get; }

    /// <summary>Gets a value when the snapshot contains the specified typed key.</summary>
    public bool TryGetValue<T>(UiKey<T> key, [MaybeNullWhen(false)] out T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Values.TryGetValue(key, out var item))
        {
            value = (T)item!;
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>Gets the snapshot value associated with the typed key.</summary>
    /// <exception cref="KeyNotFoundException">The snapshot has no value for the key.</exception>
    public T Get<T>(UiKey<T> key) => TryGetValue(key, out T? value) ? value : throw new KeyNotFoundException(key.Name);
}

/// <summary>Describes a property's transition between two committed values.</summary>
/// <param name="Name">The property name used by property change notifications.</param>
/// <param name="Previous">The previous committed value.</param>
/// <param name="Current">The new committed value.</param>
public sealed record UiPropertyChange(string Name, object? Previous, object? Current)
{
    /// <summary>Gets the typed key of the changed property when reported by a generated model.</summary>
    public object? Key { get; internal init; }
}

/// <summary>Contains one committed batch or an instruction to refresh from the current snapshot.</summary>
public sealed class UiStateChangeSet
{
    internal UiStateChangeSet(UiStateSnapshot snapshot, UiPropertyChange[] changes, bool isInvalidation = false,
        bool isTransaction = false) =>
        (Snapshot, Changes, IsInvalidation, IsTransaction) = (snapshot, Array.AsReadOnly(changes), isInvalidation, isTransaction);

    // All participants of a RAM transaction are accepted before their notifications arrive.
    internal bool IsTransaction { get; }

    /// <summary>Gets the committed snapshot for this notification.</summary>
    public UiStateSnapshot Snapshot { get; }

    /// <summary>Gets the changed properties in this batch.</summary>
    public IReadOnlyList<UiPropertyChange> Changes { get; }

    /// <summary>Gets whether the observer should refresh from the snapshot.</summary>
    public bool IsInvalidation { get; }
}
