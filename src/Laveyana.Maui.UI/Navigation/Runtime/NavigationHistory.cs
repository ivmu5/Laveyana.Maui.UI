namespace Laveyana.Maui.UI.Navigation;

internal sealed class NavigationHistory(UiNavigationOptions options)
{
    internal UiNavigationSnapshot? Navigate(UiNavigationSnapshot before, UiPageAddress page, UiNavigationReuse reuse,
        IUiPageResult? result = null)
    {
        if (result is null)
        {
            if (reuse != UiNavigationReuse.AlwaysNew && before.Current?.Page.Equals(page) == true) return null;
            if (reuse == UiNavigationReuse.SingleInScope)
            {
                int existing = Nearest(before, page);
                if (existing >= 0) return Move(before, existing);
            }
        }
        var entry = new UiNavigationEntry(result?.EntryId ?? Guid.NewGuid(), page, result);
        UiNavigationEntry[] entries = options.Mode == UiNavigationMode.Selection
            ? [entry]
            : [.. before.Entries.Take(before.Position + 1), entry];
        return Append(before, entries);
    }

    internal UiNavigationSnapshot Replace(UiNavigationSnapshot before, UiPageAddress page) =>
        Append(before, [.. before.Entries.Take(Math.Max(0, before.Position)), new UiNavigationEntry(Guid.NewGuid(), page)]);

    internal UiNavigationSnapshot? Back(UiNavigationSnapshot before)
    {
        if (BackInHistory(before) is { } previous) return previous;
        if (before.Current?.Page.Equals(options.HomePage) == true) return null;
        return Home(before);
    }

    internal UiNavigationSnapshot? BackInHistory(UiNavigationSnapshot before) => before.Temporary is not null
        ? Next(before, before.Entries, before.Position)
        : before.Position > 0 ? Move(before, before.Position - 1) : null;

    internal UiNavigationSnapshot? Forward(UiNavigationSnapshot before) =>
        options.Mode == UiNavigationMode.History && before.Temporary is null && before.Position + 1 < before.Entries.Length
            ? Move(before, before.Position + 1)
            : null;

    internal UiNavigationSnapshot? BackTo(UiNavigationSnapshot before, UiPageAddress address)
    {
        int start = before.Temporary is null ? before.Position - 1 : before.Position;
        for (int i = start; i >= 0; i--)
            if (before.Entries[i].Page.Equals(address)) return Move(before, i);
        return null;
    }

    internal UiNavigationSnapshot? Reset(UiNavigationSnapshot before, UiPageAddress? address)
    {
        if (address is null && before.Current is null) return null;
        return address is null ? Next(before, [], -1) : Next(before, [new UiNavigationEntry(Guid.NewGuid(), address)], 0);
    }

    internal UiNavigationSnapshot? Home(UiNavigationSnapshot before)
    {
        if (options.HomePage is not { } address) return null;
        if (options.HomePolicy == UiNavigationHomePolicy.Navigate) return Navigate(before, address, UiNavigationReuse.SingleTop);

        int match = Array.FindIndex(before.Entries, entry => entry.Page.Equals(address));
        if (options.HomePolicy == UiNavigationHomePolicy.ClearHistory || options.Mode == UiNavigationMode.Selection)
        {
            if (match == 0 && before.Entries.Length == 1 && before.Temporary is null) return null;
            var home = match < 0 ? new UiNavigationEntry(Guid.NewGuid(), address) : before.Entries[match];
            return Next(before, [home], 0);
        }

        if (match >= 0) return match == before.Position && before.Temporary is null ? null : Move(before, match, preserve: true);
        return Next(before, [new UiNavigationEntry(Guid.NewGuid(), address), .. before.Entries.Take(options.HistoryLimit - 1)], 0);
    }

    internal static UiNavigationSnapshot Refresh(UiNavigationSnapshot before) =>
        Next(before, before.Entries, before.Position, before.Temporary);

    internal static UiNavigationSnapshot OpenTemporary(UiNavigationSnapshot before, UiPageAddress page, IUiPageResult result) =>
        Next(before, before.Entries, before.Position, new UiNavigationEntry(result.EntryId, page, result));

    internal UiNavigationSnapshot CloseResult(UiNavigationSnapshot before, IUiPageResult result)
    {
        if (ReferenceEquals(before.Temporary?.Result, result)) return Next(before, before.Entries, before.Position);
        var remaining = before.Entries.Where(entry => !ReferenceEquals(entry.Result, result)).ToArray();
        if (remaining.Length == 0)
            return options.HomePage is { } home && !before.Current!.Page.Equals(home)
                ? Next(before, [new UiNavigationEntry(Guid.NewGuid(), home)], 0)
                : Next(before, [], -1);
        return Next(before, remaining, Math.Clamp(before.Position - 1, 0, remaining.Length - 1));
    }

    private UiNavigationSnapshot Move(UiNavigationSnapshot before, int index, bool preserve = false)
    {
        var entries = options.Mode == UiNavigationMode.Stack && !preserve ? before.Entries[..(index + 1)] : before.Entries;
        return Next(before, entries, index);
    }

    private UiNavigationSnapshot Append(UiNavigationSnapshot before, UiNavigationEntry[] entries)
    {
        if (entries.Length > options.HistoryLimit)
        {
            bool keepHome = options.HistoryLimit > 1 && options.HomePage is { } home && entries[0].Page.Equals(home);
            entries = keepHome ? [entries[0], .. entries[^(options.HistoryLimit - 1)..]] : entries[^options.HistoryLimit..];
        }
        return Next(before, entries, entries.Length - 1);
    }

    private static int Nearest(UiNavigationSnapshot before, UiPageAddress page)
    {
        int index = -1;
        int distance = int.MaxValue;
        for (int i = 0; i < before.Entries.Length; i++)
        {
            int steps = Math.Abs(i - before.Position);
            if (steps < distance && before.Entries[i].Page.Equals(page)) (index, distance) = (i, steps);
        }
        return index;
    }

    private static UiNavigationSnapshot Next(UiNavigationSnapshot before, UiNavigationEntry[] entries, int position, UiNavigationEntry? temporary = null) =>
        new(checked(before.Revision + 1), entries, position, temporary);
}
