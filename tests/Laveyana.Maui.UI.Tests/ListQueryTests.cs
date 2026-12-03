using Laveyana.Maui.UI.Lists;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class ListQueryTests
{
    private sealed record Track(string Title, string Artist, int? Bpm);

    [Test]
    public async Task MatchesSelectedFieldsWithUnicodeAndCrossFieldWords()
    {
        Track[] tracks = [new("Cafe\u0301\u00a0  mix", "Nord", 120), new("Nord", "Café", 124), new("Café", "Sud", null)];
        var index = new UiListQueryBuilder<Track>().SearchBy("title", t => t.Title).SearchBy("artist", t => t.Artist).Build(tracks);
        var options = new UiListQueryOptions
        {
            Text = "CAFE mix nord",
            Search = new() { Match = UiSearchMatch.AllWords, IgnoreDiacritics = true }
        };

        Assert.That(await index.ApplyAsync(options), Is.EqualTo(new[] { tracks[0] }));
        Assert.That(await index.ApplyAsync(options with { Search = options.Search with { Fields = ["title"] } }), Is.Empty);
        Assert.That(await index.ApplyAsync(options with
        {
            Text = "Café mix", Search = new() { Match = UiSearchMatch.Exact, MatchCase = true }
        }), Is.EqualTo(new[] { tracks[0] }));
    }

    [Test]
    public async Task SortKeepsTiesStableAndMissingValuesLastInBothDirections()
    {
        Track[] tracks = [new("A", "", 120), new("B", "", null), new("C", "", 106), new("D", "", 120)];
        var index = new UiListQueryBuilder<Track>().SortBy("bpm", t => t.Bpm).Build(tracks);
        Assert.That(await index.ApplyAsync(new() { SortBy = "bpm" }), Is.EqualTo(new[] { tracks[2], tracks[0], tracks[3], tracks[1] }));
        Assert.That(await index.ApplyAsync(new() { SortBy = "bpm", Descending = true }), Is.EqualTo(new[] { tracks[0], tracks[3], tracks[2], tracks[1] }));
        Assert.That(await index.ApplyAsync(new()), Is.EqualTo(tracks));
    }

    [Test]
    public async Task ReusesNormalizedFieldsAcrossQueriesAndHandlesWordStarts()
    {
        int calls = 0;
        var index = new UiListQueryBuilder<string>().SearchBy("word", value => { calls++; return value; })
            .Build(["road mix", "offroad", "A-road"]);
        var options = new UiListQueryOptions { Text = "road", Search = new() { Match = UiSearchMatch.WordStart } };
        Assert.That(await index.ApplyAsync(options), Is.EqualTo(new[] { "road mix", "A-road" }));
        Assert.That(await index.ApplyAsync(options with { Text = "mix" }), Is.EqualTo(new[] { "road mix" }));
        Assert.That(calls, Is.EqualTo(3));
    }

    [Test]
    public void CancelsDuringIndexingOrSorting()
    {
        using var indexing = new CancellationTokenSource();
        var index = new UiListQueryBuilder<int>()
            .SearchBy("number", n => { indexing.Cancel(); return n.ToString(); })
            .Build(Enumerable.Range(0, 1000));
        Assert.CatchAsync<OperationCanceledException>(async () =>
            await index.ApplyAsync(new() { Text = "1" }, cancellationToken: indexing.Token));

        using var sorting = new CancellationTokenSource();
        var sortIndex = new UiListQueryBuilder<int>().SortBy("n", n => n, Comparer<int>.Create((a, b) =>
        {
            sorting.Cancel();
            return a.CompareTo(b);
        })).Build(Enumerable.Range(0, 1000));
        Assert.CatchAsync<OperationCanceledException>(async () =>
            await sortIndex.ApplyAsync(new() { SortBy = "n" }, cancellationToken: sorting.Token));
    }

    [Test]
    public async Task SupportsApplicationMatcherAndComparer()
    {
        var index = new UiListQueryBuilder<string>().SearchBy("name", value => value)
            .SortBy("length", value => value.Length, Comparer<int>.Create((a, b) => b.CompareTo(a)))
            .Build(["map", "maps", "MAP"], (field, query, _) => field.StartsWith(query, StringComparison.Ordinal));
        var result = await index.ApplyAsync(new() { Text = "map", SortBy = "length" });
        Assert.That(result, Is.EqualTo(new[] { "maps", "map" }));
    }
}
