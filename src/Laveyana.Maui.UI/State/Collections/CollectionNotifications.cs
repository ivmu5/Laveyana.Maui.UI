using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Laveyana.Maui.UI.State.Collections;

internal sealed class CollectionNotifications<T>(object sender, UiCollectionNotificationMode mode)
{
    private static readonly PropertyChangedEventArgs CountChanged = new("Count");
    private static readonly PropertyChangedEventArgs IndexerChanged = new("Item[]");
    private static readonly NotifyCollectionChangedEventArgs Reset = new(NotifyCollectionChangedAction.Reset);

    internal event PropertyChangedEventHandler? PropertyChanged;
    internal event NotifyCollectionChangedEventHandler? CollectionChanged;
    internal event EventHandler<UiCollectionChangeSet<T>>? BatchChanged;
    internal event Action? EmptyBatchEnded;

    internal void CompleteEmptyBatch()
    {
        List<Exception>? failures = null;
        Inform(EmptyBatchEnded, static complete => complete(), ref failures);
        if (failures is not null) throw new AggregateException(failures).Flatten();
    }

    internal void Publish(UiCollectionChangeSet<T> batch)
    {
        List<Exception>? failures = null;
        if (batch.OldCount != batch.NewCount)
            Inform(Volatile.Read(ref PropertyChanged), handler => handler(sender, CountChanged), ref failures);
        Inform(Volatile.Read(ref PropertyChanged), handler => handler(sender, IndexerChanged), ref failures);
        if (Volatile.Read(ref CollectionChanged) is { } collectionChanged)
        {
            var args = ToStandardEvent(batch);
            Inform(collectionChanged, handler => handler(sender, args), ref failures);
        }
        Inform(Volatile.Read(ref BatchChanged), handler => handler(sender, batch), ref failures);
        if (failures is not null) throw new AggregateException(failures).Flatten();
    }

    private NotifyCollectionChangedEventArgs ToStandardEvent(UiCollectionChangeSet<T> batch)
    {
        if (batch.IsReset || batch.Changes.Count != 1) return Reset;
        var change = batch.Changes[0];
        if (Math.Max(change.OldEntries.Count, change.NewEntries.Count) == 1)
        {
            return change.Action switch
            {
                NotifyCollectionChangedAction.Add => new(change.Action, (object?)change.NewEntries[0].Item, change.NewIndex),
                NotifyCollectionChangedAction.Remove => new(change.Action, (object?)change.OldEntries[0].Item, change.OldIndex),
                NotifyCollectionChangedAction.Replace => new(change.Action, change.NewEntries[0].Item, change.OldEntries[0].Item, change.NewIndex),
                NotifyCollectionChangedAction.Move => new(change.Action, (object?)change.NewEntries[0].Item, change.NewIndex, change.OldIndex),
                _ => Reset,
            };
        }

        if (mode == UiCollectionNotificationMode.SingleItemOrReset) return Reset;
        return change.Action switch
        {
            NotifyCollectionChangedAction.Add => new(change.Action, Items(change.NewEntries), change.NewIndex),
            NotifyCollectionChangedAction.Remove => new(change.Action, Items(change.OldEntries), change.OldIndex),
            NotifyCollectionChangedAction.Replace => new(change.Action, Items(change.NewEntries), Items(change.OldEntries), change.NewIndex),
            NotifyCollectionChangedAction.Move => new(change.Action, Items(change.NewEntries), change.NewIndex, change.OldIndex),
            _ => Reset,
        };
    }

    private static IList Items(IReadOnlyList<UiCollectionEntry<T>> entries) => entries.Select(static entry => entry.Item).ToArray();

    private static void Inform<THandler>(THandler? handlers, Action<THandler> invoke, ref List<Exception>? failures) where THandler : Delegate
    {
        if (handlers is null) return;
        foreach (THandler handler in handlers.GetInvocationList())
        {
            try { invoke(handler); }
            catch (Exception failure) { (failures ??= []).Add(failure); }
        }
    }
}
