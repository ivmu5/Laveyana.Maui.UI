namespace Laveyana.Maui.UI.Notifications;

// Own only recent display lines, never application entities or an unbounded event history.
internal sealed class NotificationAccumulation(string key, int capacity)
{
    private const int MaximumLineLength = 512;
    private readonly Queue<string> _recent = new(capacity);
    internal string Key { get; } = key;
    internal long Count { get; private set; }

    internal void Append(ReadOnlySpan<string> recentItems, int eventCount)
    {
        // A missing prefix in this batch also displaces the prior preview.
        if (eventCount > recentItems.Length) _recent.Clear();
        foreach (string item in recentItems) AppendLine(item);
        Count += Math.Min(eventCount, long.MaxValue - Count);
    }

    private void AppendLine(string item)
    {
        if (item.Length > MaximumLineLength)
        {
            int length = MaximumLineLength - 1;
            if (char.IsHighSurrogate(item[length - 1])) length--;
            item = item[..length] + "…";
        }
        // A caller contributes one logical line; prevent embedded line breaks
        // from defeating the bounded preview.
        item = item.ReplaceLineEndings(" ");
        if (_recent.Count == capacity) _recent.Dequeue();
        _recent.Enqueue(item);
    }

    internal string FormatTitle(string title) => $"{title} ({Count:N0})";

    internal string FormatMessage()
    {
        if (_recent.Count == 0) return string.Empty;
        long omitted = Count - _recent.Count;
        string header = omitted > 0 ? $"… (+{omitted:N0}){Environment.NewLine}" : string.Empty;
        int length = header.Length + _recent.Count * 2 + (_recent.Count - 1) * Environment.NewLine.Length;
        foreach (string item in _recent) length += item.Length;
        return string.Create(length, (Header: header, Recent: _recent), static (buffer, state) =>
        {
            state.Header.AsSpan().CopyTo(buffer);
            buffer = buffer[state.Header.Length..];
            ReadOnlySpan<char> separator = [];
            foreach (string item in state.Recent)
            {
                separator.CopyTo(buffer);
                buffer = buffer[separator.Length..];
                buffer[0] = '•';
                buffer[1] = ' ';
                item.AsSpan().CopyTo(buffer[2..]);
                buffer = buffer[(item.Length + 2)..];
                separator = Environment.NewLine;
            }
        });
    }
}
