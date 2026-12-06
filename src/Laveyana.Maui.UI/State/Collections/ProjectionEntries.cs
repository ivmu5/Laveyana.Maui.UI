using System.Collections;

namespace Laveyana.Maui.UI.State.Collections;

// Immutable, fixed-size pages preserve O(1) indexing and existing snapshot/enumerator
// semantics. Only affected pages are copied for a local edit; the directory is shallow.
// Arrays are private, never pooled or reused after publication.
internal sealed class ProjectionEntries<T> : IReadOnlyList<UiCollectionEntry<T>>
{
    internal const int PageSize = 256;
    internal static readonly ProjectionEntries<T> Empty = new([], 0);
    private readonly UiCollectionEntry<T>[][] _pages;

    private ProjectionEntries(UiCollectionEntry<T>[][] pages, int count) => (_pages, Count) = (pages, count);

    public int Count { get; }
    public UiCollectionEntry<T> this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            return _pages[index / PageSize][index % PageSize];
        }
    }

    private static int PageCount(int count) => count == 0 ? 0 : (count - 1) / PageSize + 1;
    private static int PageLength(int page, int count) => Math.Min(PageSize, count - page * PageSize);

    // Takes exclusive ownership of the supplied array; no caller may mutate it.
    internal static ProjectionEntries<T> FromArray(UiCollectionEntry<T>[] entries)
    {
        if (entries.Length == 0) return Empty;
        var pages = new UiCollectionEntry<T>[PageCount(entries.Length)][];
        if (pages.Length == 1) pages[0] = entries;
        else
            for (int page = 0; page < pages.Length; page++)
            {
                int length = PageLength(page, entries.Length);
                pages[page] = new UiCollectionEntry<T>[length];
                Array.Copy(entries, page * PageSize, pages[page], 0, length);
            }
        return new(pages, entries.Length);
    }

    internal ProjectionEntries<T> Insert(int index, UiCollectionEntry<T> entry)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Count);
        int count = checked(Count + 1);
        var pages = CopyDirectory(count);
        PreparePages(pages, count, index, count - 1);
        int start = index / PageSize * PageSize;
        CopyRange(start, pages, start, index - start);
        pages[index / PageSize][index % PageSize] = entry;
        CopyRange(index, pages, index + 1, Count - index);
        return new(pages, count);
    }

    internal ProjectionEntries<T> RemoveAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        int count = Count - 1;
        if (count == 0) return Empty;
        var pages = CopyDirectory(count);
        if (index < count)
        {
            PreparePages(pages, count, index, count - 1);
            int start = index / PageSize * PageSize;
            CopyRange(start, pages, start, index - start);
            CopyRange(index + 1, pages, index, count - index);
        }
        else if (count % PageSize != 0)
        {
            int page = pages.Length - 1;
            pages[page] = new UiCollectionEntry<T>[PageLength(page, count)];
            CopyRange(page * PageSize, pages, page * PageSize, pages[page].Length);
        }
        return new(pages, count);
    }

    internal ProjectionEntries<T> Move(int oldIndex, int newIndex)
    {
        var entry = this[oldIndex];
        _ = this[newIndex];
        if (oldIndex == newIndex) return this;
        var pages = CopyDirectory(Count);
        int first = Math.Min(oldIndex, newIndex);
        int last = Math.Max(oldIndex, newIndex);
        PreparePages(pages, Count, first, last);
        int start = first / PageSize * PageSize;
        int end = last / PageSize == pages.Length - 1 ? Count : (last / PageSize + 1) * PageSize;
        CopyRange(start, pages, start, first - start);
        CopyRange(last + 1, pages, last + 1, end - last - 1);
        if (oldIndex < newIndex) CopyRange(oldIndex + 1, pages, oldIndex, newIndex - oldIndex);
        else CopyRange(newIndex, pages, newIndex + 1, oldIndex - newIndex);
        pages[newIndex / PageSize][newIndex % PageSize] = entry;
        return new(pages, Count);
    }

    private UiCollectionEntry<T>[][] CopyDirectory(int count)
    {
        var pages = new UiCollectionEntry<T>[PageCount(count)][];
        Array.Copy(_pages, pages, Math.Min(_pages.Length, pages.Length));
        return pages;
    }

    private static void PreparePages(UiCollectionEntry<T>[][] pages, int count, int first, int last)
    {
        for (int page = first / PageSize; page <= last / PageSize; page++)
            pages[page] = new UiCollectionEntry<T>[PageLength(page, count)];
    }

    private void CopyRange(int source, UiCollectionEntry<T>[][] destination, int target, int length)
    {
        while (length > 0)
        {
            var from = _pages[source / PageSize];
            var to = destination[target / PageSize];
            int fromOffset = source % PageSize, toOffset = target % PageSize;
            int take = Math.Min(length, Math.Min(from.Length - fromOffset, to.Length - toOffset));
            Array.Copy(from, fromOffset, to, toOffset, take);
            source += take;
            target += take;
            length -= take;
        }
    }

    public IEnumerator<UiCollectionEntry<T>> GetEnumerator()
    {
        foreach (var page in _pages)
            foreach (var entry in page) yield return entry;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
