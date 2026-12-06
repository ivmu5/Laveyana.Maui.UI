namespace Laveyana.Maui.UI.Notifications;

// Own only recent display lines, never application entities or an unbounded event history.
internal sealed class NotificationAccumulation(string key, int capacity)
{
    private const int MaximumLineLength = 512;
    private readonly Queue<string> _recent = new(capacity);
    internal string Key { get; } = key;
    internal long Count { get; private set; }

    internal void Append(string item)
    {
        if (item.Length > MaximumLineLength)
        {
            int length = MaximumLineLength - 1;
            if (char.IsHighSurrogate(item[length - 1])) length--;
            item = item[..length] + "…";
        }
        // A caller contributes one logical line; prevent embedded line breaks
        // from defeating the bounded preview.
        item = item.Replace('\r', ' ').Replace('\n', ' ').Replace('\u0085', ' ')
            .Replace('\u2028', ' ').Replace('\u2029', ' ');
        if (_recent.Count == capacity) _recent.Dequeue();
        _recent.Enqueue(item);
        if (Count < long.MaxValue) Count++;
    }

    internal string FormatTitle(string title) => $"{title} ({Count:N0})";

    internal string FormatMessage()
    {
        var lines = new System.Text.StringBuilder();
        long omitted = Count - _recent.Count;
        if (omitted > 0) lines.Append("… (+").Append(omitted.ToString("N0")).AppendLine(")");
        foreach (string item in _recent)
        {
            if (lines.Length != 0 && lines[^1] != '\n') lines.AppendLine();
            lines.Append("• ").Append(item);
        }
        return lines.ToString();
    }
}
