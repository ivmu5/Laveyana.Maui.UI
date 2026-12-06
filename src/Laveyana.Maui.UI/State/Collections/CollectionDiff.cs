using System.Collections.Specialized;

namespace Laveyana.Maui.UI.State.Collections;

internal static class CollectionDiff<T>
{
    internal const int MaximumDiffWindow = 64;

    internal static bool SameItem(T left, T right) => typeof(T).IsValueType
        ? EqualityComparer<T>.Default.Equals(left, right)
        : ReferenceEquals(left, right);

    internal static IReadOnlyList<UiCollectionChange<T>>? Create(IReadOnlyList<UiCollectionEntry<T>> previous,
        IReadOnlyList<UiCollectionEntry<T>> next, int detailLimit)
    {
        int start = 0;
        int previousEnd = previous.Count;
        int nextEnd = next.Count;
        while (start < previousEnd && start < nextEnd && SameEntry(previous[start], next[start])) start++;
        while (previousEnd > start && nextEnd > start && SameEntry(previous[previousEnd - 1], next[nextEnd - 1]))
        {
            previousEnd--;
            nextEnd--;
        }

        int oldCount = previousEnd - start;
        int newCount = nextEnd - start;
        if (oldCount == 0 && newCount == 0) return [];
        if (Math.Max(oldCount, newCount) > detailLimit) return null;
        if (oldCount == 0) return Single(Add(start, Slice(next, start, newCount)));
        if (newCount == 0) return Single(Remove(start, Slice(previous, start, oldCount)));
        if (Math.Max(oldCount, newCount) > MaximumDiffWindow) return null;

        var changes = new List<UiCollectionChange<T>>();
        var working = Slice(previous, start, oldCount).ToList();
        var retained = new HashSet<UiCollectionEntryId>();
        for (int i = start; i < nextEnd; i++) retained.Add(next[i].Id);

        for (int i = working.Count - 1; i >= 0; i--)
        {
            if (retained.Contains(working[i].Id)) continue;
            changes.Add(Remove(start + i, [working[i]]));
            working.RemoveAt(i);
        }

        for (int index = 0; index < newCount; index++)
        {
            var desired = next[start + index];
            int oldIndex = working.FindIndex(index, entry => entry.Id == desired.Id);
            if (oldIndex == -1)
            {
                working.Insert(index, desired);
                changes.Add(Add(start + index, [desired]));
                continue;
            }

            var existing = working[oldIndex];
            if (oldIndex != index)
            {
                working.RemoveAt(oldIndex);
                working.Insert(index, existing);
                changes.Add(Move(start + oldIndex, start + index, [existing]));
            }

            if (SameItem(existing.Item, desired.Item)) continue;
            working[index] = desired;
            changes.Add(Replace(start + index, [existing], [desired]));
        }

        return changes.Count <= detailLimit ? changes.AsReadOnly() : null;
    }

    internal static IReadOnlyList<UiCollectionChange<T>> Single(UiCollectionChange<T> change) => Array.AsReadOnly(new[] { change });

    internal static UiCollectionChange<T> Add(int index, UiCollectionEntry<T>[] entries) =>
        new(NotifyCollectionChangedAction.Add, -1, index, [], entries);

    internal static UiCollectionChange<T> Remove(int index, UiCollectionEntry<T>[] entries) =>
        new(NotifyCollectionChangedAction.Remove, index, -1, entries, []);

    internal static UiCollectionChange<T> Move(int oldIndex, int newIndex, UiCollectionEntry<T>[] entries) =>
        new(NotifyCollectionChangedAction.Move, oldIndex, newIndex, entries, entries);

    internal static UiCollectionChange<T> Replace(int index, UiCollectionEntry<T>[] previous, UiCollectionEntry<T>[] entries) =>
        new(NotifyCollectionChangedAction.Replace, index, index, previous, entries);

    internal static UiCollectionEntry<T>[] Slice(IReadOnlyList<UiCollectionEntry<T>> entries, int start, int count)
    {
        var result = new UiCollectionEntry<T>[count];
        for (int i = 0; i < count; i++) result[i] = entries[start + i];
        return result;
    }

    private static bool SameEntry(UiCollectionEntry<T> left, UiCollectionEntry<T> right) =>
        left.Id == right.Id && SameItem(left.Item, right.Item);
}
