using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Laveyana.Maui.UI.Lists;

/// <summary>Defines how a query matches the selected fields of a list item.</summary>
public enum UiSearchMatch
{
    /// <summary>Finds the query anywhere within one field.</summary>
    Contains,
    /// <summary>Finds the query at the start of a word within one field.</summary>
    WordStart,
    /// <summary>Matches the entire field.</summary>
    Exact,
    /// <summary>Requires every query word to occur in at least one selected field.</summary>
    AllWords,
    /// <summary>Requires a query word to occur in at least one selected field.</summary>
    AnyWord
}

/// <summary>Configuration for a list search. A null field selection uses all registered fields.</summary>
public sealed record UiSearchOptions
{
    /// <summary>Selected field keys.</summary>
    public IReadOnlyCollection<string>? Fields { get; init; }
    /// <summary>Rule for matching values.</summary>
    public UiSearchMatch Match { get; init; }
    /// <summary>Uses case-sensitive ordinal comparison.</summary>
    public bool MatchCase { get; init; }
    /// <summary>Treats accented and unaccented letters alike.</summary>
    public bool IgnoreDiacritics { get; init; }
    /// <summary>Treats consecutive whitespace like a single space.</summary>
    public bool NormalizeWhitespace { get; init; } = true;
}

/// <summary>Search and sort settings suitable for saving with a list's other preferences.</summary>
public sealed record UiListQueryOptions
{
    /// <summary>Query entered by the user.</summary>
    public string? Text { get; init; }
    /// <summary>Search configuration.</summary>
    public UiSearchOptions Search { get; init; } = new();
    /// <summary>Sort criterion key. Null preserves source order.</summary>
    public string? SortBy { get; init; }
    /// <summary>Reverses the selected criterion. Missing values still appear last.</summary>
    public bool Descending { get; init; }
}

/// <summary>Registers fields and comparisons for a snapshot of a list.</summary>
public sealed class UiListQueryBuilder<T>
{
    private readonly Dictionary<string, Func<T, string?>> _fields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<T, T, bool, int>> _sorts = new(StringComparer.Ordinal);

    /// <summary>Registers a searchable text field.</summary>
    public UiListQueryBuilder<T> SearchBy(string key, Func<T, string?> select)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(select);
        _fields.Add(key, select);
        return this;
    }

    /// <summary>Registers a typed sort criterion with an optional comparer.</summary>
    public UiListQueryBuilder<T> SortBy<TKey>(string key, Func<T, TKey> select, IComparer<TKey>? comparer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(select);
        comparer ??= Comparer<TKey>.Default;
        _sorts.Add(key, (left, right, descending) =>
        {
            var a = select(left);
            var b = select(right);
            if (a is null) return b is null ? 0 : 1;
            if (b is null) return -1;
            return descending ? comparer.Compare(b, a) : comparer.Compare(a, b);
        });
        return this;
    }

    /// <summary>Creates a queryable snapshot. Selectors can run on a worker thread.</summary>
    public UiListQuery<T> Build(IEnumerable<T> source,
        Func<string, string, UiSearchOptions, bool>? matchField = null) =>
        new(source, _fields.ToArray(), new(_sorts, StringComparer.Ordinal), matchField);
}

/// <summary>Filters and stably sorts a snapshot without changing the source collection.</summary>
public sealed class UiListQuery<T>
{
    private readonly T[] _items;
    private readonly KeyValuePair<string, Func<T, string?>>[] _fields;
    private readonly Dictionary<string, Func<T, T, bool, int>> _sorts;
    private readonly Func<string, string, UiSearchOptions, bool>? _matchField;
    private readonly ConcurrentDictionary<(int Field, bool Diacritics, bool Whitespace), string[]> _index = new();

    internal UiListQuery(IEnumerable<T> source, KeyValuePair<string, Func<T, string?>>[] fields,
        Dictionary<string, Func<T, T, bool, int>> sorts, Func<string, string, UiSearchOptions, bool>? matchField)
    {
        _items = source.ToArray();
        _fields = fields;
        _sorts = sorts;
        _matchField = matchField;
    }

    /// <summary>Runs a query off the caller's thread and supports cancellation during indexing, matching and sorting.</summary>
    public async Task<IReadOnlyList<T>> ApplyAsync(UiListQueryOptions options,
        TimeSpan debounce = default, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (debounce != TimeSpan.Zero) await Task.Delay(debounce, cancellationToken).ConfigureAwait(false);
        var search = options.Search with { Fields = options.Search.Fields?.ToArray() };
        return await Task.Run(() => Apply(options with { Search = search }, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    private IReadOnlyList<T> Apply(UiListQueryOptions options, CancellationToken token)
    {
        var search = options.Search;
        string query = Normalize(options.Text ?? "", search.IgnoreDiacritics, search.NormalizeWhitespace).Trim();
        if (query.Length == 0 && (options.SortBy is null || !_sorts.ContainsKey(options.SortBy)))
            return Array.AsReadOnly(_items);

        string[][] fields = query.Length == 0 ? [] : GetFields(search, token);
        var comparison = search.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string[] words = search.Match is UiSearchMatch.AllWords or UiSearchMatch.AnyWord
            ? query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            : [];
        var selected = new List<int>(_items.Length);
        for (int i = 0; i < _items.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (query.Length == 0 || Matches(i)) selected.Add(i);
        }

        if (options.SortBy is { } key && _sorts.TryGetValue(key, out var sort))
        {
            try
            {
                selected.Sort((a, b) =>
                {
                    token.ThrowIfCancellationRequested();
                    int order = sort(_items[a], _items[b], options.Descending);
                    return order == 0 ? a.CompareTo(b) : order;
                });
            }
            catch (InvalidOperationException ex) when (ex.InnerException is OperationCanceledException && token.IsCancellationRequested)
            {
                token.ThrowIfCancellationRequested();
            }
        }

        var result = new T[selected.Count];
        for (int i = 0; i < result.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            result[i] = _items[selected[i]];
        }
        return result;

        bool Matches(int index)
        {
            if (_matchField is not null)
            {
                foreach (var field in fields)
                    if (_matchField(field[index], query, search)) return true;
                return false;
            }

            return search.Match switch
            {
                UiSearchMatch.Exact => Find(query, index, static (value, text, mode) => value.Equals(text, mode)),
                UiSearchMatch.WordStart => Find(query, index, StartsWord),
                UiSearchMatch.AllWords => MatchWords(index, all: true),
                UiSearchMatch.AnyWord => MatchWords(index, all: false),
                _ => Find(query, index, Contains)
            };
        }

        bool MatchWords(int index, bool all)
        {
            foreach (string word in words)
                if (Find(word, index, Contains) != all) return !all;
            return all;
        }

        bool Find(string needle, int index, Func<string, string, StringComparison, bool> match)
        {
            foreach (var field in fields)
                if (match(field[index], needle, comparison)) return true;
            return false;
        }
    }

    private string[][] GetFields(UiSearchOptions search, CancellationToken token)
    {
        var result = new List<string[]>(_fields.Length);
        var selected = search.Fields?.ToHashSet(StringComparer.Ordinal);
        for (int field = 0; field < _fields.Length; field++)
        {
            var (key, select) = _fields[field];
            if (selected is not null && !selected.Contains(key)) continue;
            var cacheKey = (field, search.IgnoreDiacritics, search.NormalizeWhitespace);
            if (!_index.TryGetValue(cacheKey, out var values))
            {
                values = new string[_items.Length];
                for (int i = 0; i < _items.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    values[i] = Normalize(select(_items[i]) ?? "", search.IgnoreDiacritics, search.NormalizeWhitespace);
                }
                values = _index.GetOrAdd(cacheKey, values);
            }
            result.Add(values);
        }
        return result.ToArray();
    }

    private static bool Contains(string value, string needle, StringComparison comparison) =>
        value.Contains(needle, comparison);

    private static bool StartsWord(string value, string needle, StringComparison comparison)
    {
        int start = 0;
        while (start < value.Length)
        {
            int offset = value.IndexOf(needle, start, comparison);
            if (offset < 0) return false;
            if (offset == 0) return true;
            int previous = offset - 1;
            if (previous > 0 && char.IsLowSurrogate(value[previous])) previous--;
            if (!Rune.TryGetRuneAt(value, previous, out var rune) || !Rune.IsLetterOrDigit(rune)) return true;
            start = offset + 1;
        }
        return false;
    }

    private static string Normalize(string value, bool ignoreDiacritics, bool normalizeWhitespace)
    {
        try { value = value.Normalize(ignoreDiacritics ? NormalizationForm.FormD : NormalizationForm.FormC); }
        catch (ArgumentException) { return value; }

        if (!ignoreDiacritics && (!normalizeWhitespace || !value.Any(char.IsWhiteSpace))) return value;
        var normalized = new StringBuilder(value.Length);
        bool space = false;
        foreach (Rune rune in value.EnumerateRunes())
        {
            if (ignoreDiacritics && Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark) continue;
            if (normalizeWhitespace && Rune.IsWhiteSpace(rune))
            {
                space = normalized.Length > 0;
                continue;
            }
            if (space) normalized.Append(' ');
            space = false;
            normalized.Append(rune.ToString());
        }
        return normalized.ToString();
    }
}
