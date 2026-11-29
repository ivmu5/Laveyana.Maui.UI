namespace Laveyana.Maui.UI.Layout;

/// <summary>Geometry for a virtual list containing a flattened pre-order hierarchy.</summary>
public static class UiTreeListMath
{
    /// <summary>Builds an array of parent indexes. Root entries use -1.</summary>
    public static int[] ParentIndexes(IReadOnlyList<int> depths)
    {
        ArgumentNullException.ThrowIfNull(depths);
        var parents = new int[depths.Count];
        var ancestors = new Stack<int>();
        for (int index = 0; index < depths.Count; index++)
        {
            int depth = depths[index];
            while (ancestors.TryPeek(out int ancestor) && depths[ancestor] >= depth)
                ancestors.Pop();
            parents[index] = ancestors.TryPeek(out int parent) ? parent : -1;
            ancestors.Push(index);
        }
        return parents;
    }

    /// <summary>Fills the caller's buffer with the nearest ancestor row indexes, from outermost to innermost.</summary>
    public static int PinnedParents(ReadOnlySpan<int> parents, int row, Span<int> destination)
    {
        if ((uint)row >= (uint)parents.Length) return 0;
        int count = 0;
        for (int parent = parents[row]; (uint)parent < (uint)row && count < destination.Length; parent = parents[parent])
        {
            destination[count++] = parent;
            row = parent;
        }
        destination[..count].Reverse();
        return count;
    }
}
