using System.Collections;
using System.Collections.Specialized;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Collections;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class ObservableCollectionViewTests
{
    [Test]
    public void LiveViewsUseOnlyTheirDeclaredKeysAndRetainDuplicateOrder()
    {
        var repeated = new ObservableTrack { TrackId = 1, Rank = 3 };
        var other = new ObservableTrack { TrackId = 2, Rank = 3 };
        var source = new UiObservableCollection<ObservableTrack>([repeated, other, repeated]);
        int predicates = 0;
        using var sorted = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = item => { predicates++; return item.Visible; },
            Sort = Comparer<ObservableTrack>.Create(static (left, right) => left.Rank.CompareTo(right.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Visible).On(ObservableTrack.ObservableKeys.Rank),
        });
        using var unsorted = new UiCollectionView<ObservableTrack>(source);
        var occurrences = sorted.KeyBy(static item => item.TrackId)[1].ToArray();
        Assert.That(sorted.CaptureEntries(), Is.EqualTo(source.CaptureEntries()));
        Assert.That(occurrences, Is.EqualTo(new[] { source.GetEntry(0).Id, source.GetEntry(2).Id }));

        repeated.Note = "unrelated";
        Assert.That(predicates, Is.EqualTo(3));
        Assert.That(sorted.Revision, Is.Zero);

        repeated.Rank = 1;
        Assert.That(sorted.CaptureEntries().Select(entry => entry.Id), Is.EqualTo(new[] { occurrences[0], occurrences[1], source.GetEntry(1).Id }));
        Assert.That(unsorted.Revision, Is.Zero);
        Assert.That(sorted.IndexOfEntry(occurrences[1]), Is.EqualTo(1));
        Assert.That(sorted[sorted.IndexOfEntry(occurrences[1])], Is.SameAs(repeated));

        repeated.Visible = false;
        Assert.That(sorted, Is.EqualTo(new[] { other }));
        Assert.That(sorted.IndexOfEntry(occurrences[1]), Is.EqualTo(-1));
        repeated.Visible = true;
        Assert.That(sorted.IndexOfEntry(occurrences[1]), Is.EqualTo(1));
        Assert.Throws<NotSupportedException>(() => ((IList)sorted).Clear());
    }

    [Test]
    public void RemovedAndReplacedOccurrencesReleaseSubscriptionsAfterTheLastReference()
    {
        var repeated = new ObservableTrack { TrackId = 1, Rank = 9 };
        var survivor = new ObservableTrack { TrackId = 2, Rank = 3 };
        var source = new UiObservableCollection<ObservableTrack>([repeated, survivor, repeated]);
        int predicates = 0;
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = item => { predicates++; return item.Visible; },
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Visible),
        });

        source.RemoveAt(0);
        repeated.Visible = false;
        Assert.That(view, Is.EqualTo(new[] { survivor }));
        repeated.Visible = true;
        Assert.That(view, Is.EqualTo(new[] { survivor, repeated }));

        var replacement = new ObservableTrack { TrackId = 1, Rank = 9 };
        var retained = source.GetEntry(1).Id;
        source.Synchronize([survivor, replacement], static track => track.TrackId);
        Assert.That(view.GetEntry(1).Id, Is.EqualTo(retained));

        int before = predicates;
        repeated.Visible = false;
        Assert.That(predicates, Is.EqualTo(before));
        replacement.Visible = false;
        Assert.That(view, Is.EqualTo(new[] { survivor }));
        source.Clear();
        before = predicates;
        survivor.Visible = false;
        Assert.That(predicates, Is.EqualTo(before));
        Assert.That(view, Is.Empty);
    }

    [Test]
    public void DeferredKeepsOnePendingRefreshAndOnDemandWaitsForRefresh()
    {
        var dispatcher = new QueueDispatcher();
        var source = new UiObservableCollection<int>();
        using var deferred = new UiCollectionView<int>(source, new()
        {
            Mode = UiCollectionViewMode.Deferred,
            DeferredDispatcher = dispatcher,
            DetailLimit = 5,
        });
        using var onDemand = new UiCollectionView<int>(source, new() { Mode = UiCollectionViewMode.OnDemand });
        var batches = new List<UiCollectionChangeSet<int>>();
        deferred.BatchChanged += (_, batch) => batches.Add(batch);

        for (int i = 0; i < 200; i++) source.Add(i);
        Assert.That(dispatcher.Pending, Is.EqualTo(1));
        Assert.That(deferred.IsRefreshPending, Is.True);
        Assert.That(onDemand.IsRefreshPending, Is.True);
        Assert.That(deferred, Is.Empty);
        Assert.That(onDemand, Is.Empty);

        dispatcher.Drain();
        Assert.That(deferred.SequenceEqual(source), Is.True);
        Assert.That(deferred.IsRefreshPending, Is.False);
        Assert.That(onDemand, Is.Empty);
        Assert.That(batches.Single().IsReset, Is.True);

        onDemand.Refresh();
        Assert.That(onDemand.SequenceEqual(source), Is.True);
        Assert.That(onDemand.IsRefreshPending, Is.False);
    }

    [Test]
    public void FailedDispatchCanBeRetriedAndDisposalCancelsQueuedProjection()
    {
        var dispatcher = new QueueDispatcher { AcceptsWork = false };
        var source = new UiObservableCollection<int>(owner: dispatcher);
        var view = new UiCollectionView<int>(source, new()
        {
            Mode = UiCollectionViewMode.Deferred,
            DeferredDispatcher = dispatcher,
        });

        source.Add(1);
        Assert.That(view.IsRefreshPending, Is.True);
        Assert.That(dispatcher.Pending, Is.Zero);
        dispatcher.AcceptsWork = true;
        source.Add(2);
        Assert.That(dispatcher.Pending, Is.EqualTo(1));

        view.Refresh();
        Assert.That(view, Is.EqualTo(new[] { 1, 2 }));
        source.Add(3);
        Assert.That(dispatcher.Pending, Is.EqualTo(1));
        view.Dispose();
        view.Dispose();
        dispatcher.Drain();

        source.Add(4);
        Assert.That(view, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(dispatcher.Pending, Is.Zero);
        Assert.Throws<ObjectDisposedException>(view.Refresh);
    }

    [Test]
    public void LeavingOwnerContextCannotDisposeAnOpenBatchOrWrite()
    {
        var dispatcher = new QueueDispatcher();
        var source = new UiObservableCollection<int>(owner: dispatcher);
        using var scope = source.BeginUpdate();
        source.Add(5);

        dispatcher.IsDispatchRequired = true;
        Assert.Throws<InvalidOperationException>(scope.Dispose);
        Assert.Throws<InvalidOperationException>(() => source.Add(9));
        Assert.Throws<InvalidOperationException>(() => source.CaptureEntries());
        Assert.That(source.Revision, Is.Zero);
        dispatcher.IsDispatchRequired = false;

        scope.Dispose();
        Assert.That(source.Revision, Is.EqualTo(1));
        Assert.That(source, Is.EqualTo(new[] { 5 }));
    }

    [Test]
    public void LiveRefreshDrainsAReentrantInvalidationFromAnItemObserver()
    {
        var original = new ObservableTrack { TrackId = 1 };
        var replacement = new ObservableTrack { TrackId = 2 };
        var source = new UiObservableCollection<ObservableTrack>([original]);
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = static item => item.Visible,
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Visible),
        });
        view.CollectionChanged += (_, change) =>
        {
            if (change.Action == NotifyCollectionChangedAction.Remove) source.Add(replacement);
        };

        original.Visible = false;

        Assert.That(view, Is.EqualTo(new[] { replacement }));
        Assert.That(view.Revision, Is.EqualTo(2));
        Assert.That(view.IsRefreshPending, Is.False);
    }

    [Test]
    public void LiveProjectionWaitsForSourceCommitEvenWhenAnItemChangesInsideTheBatch()
    {
        var first = new ObservableTrack { TrackId = 1 };
        var added = new ObservableTrack { TrackId = 2 };
        var source = new UiObservableCollection<ObservableTrack>([first]);
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = static item => item.Visible,
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Visible),
        });

        using (source.BeginUpdate())
        {
            source.Add(added);
            first.Visible = false;
            Assert.That(view, Is.EqualTo(new[] { first }));
            Assert.That(view.Revision, Is.Zero);
        }

        Assert.That(view, Is.EqualTo(new[] { added }));
        Assert.That(view.Revision, Is.EqualTo(1));
        using (source.BeginUpdate())
        {
            added.Visible = false;
            Assert.That(view, Is.EqualTo(new[] { added }));
        }

        Assert.That(view, Is.Empty);
        Assert.That(view.Revision, Is.EqualTo(2));
        Assert.That(source.Revision, Is.EqualTo(1));
    }

    [Test]
    public void SingleItemMoveAcrossTenThousandEntriesUsesOnePredicateAndLogarithmicComparisons()
    {
        const int count = 10_000;
        var tracks = Enumerable.Range(0, count).Select(i => new ObservableTrack { TrackId = i, Rank = i }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(tracks);
        int predicates = 0, comparisons = 0;
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = item => { predicates++; return item.Visible; },
            Sort = Comparer<ObservableTrack>.Create((left, right) => { comparisons++; return left.Rank.CompareTo(right.Rank); }),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank).On(ObservableTrack.ObservableKeys.Visible),
        });
        var snapshot = view.CaptureEntries();
        NotifyCollectionChangedEventArgs? moved = null;
        view.CollectionChanged += (_, change) => moved = change;
        predicates = comparisons = 0;

        tracks[0].Rank = count + 1;

        Assert.That(predicates, Is.EqualTo(1));
        Assert.That(comparisons, Is.LessThanOrEqualTo(15));
        Assert.That(moved!.Action, Is.EqualTo(NotifyCollectionChangedAction.Move));
        Assert.That(moved.OldStartingIndex, Is.Zero);
        Assert.That(moved.NewStartingIndex, Is.EqualTo(count - 1));
        Assert.That(view.GetEntry(count - 1).Id, Is.EqualTo(snapshot[0].Id));
        Assert.That(snapshot[0].Item, Is.SameAs(tracks[0]));
        Assert.That(view.SequenceEqual(tracks.OrderBy(item => item.Rank)), Is.True);

        predicates = comparisons = 0;
        tracks[0].Rank++;
        Assert.That(view.Revision, Is.EqualTo(1));
        Assert.That(predicates, Is.EqualTo(1));
        Assert.That(comparisons, Is.LessThanOrEqualTo(15));
    }

    [Test]
    public void IncrementalFilterUsesSourceOrderForEqualRanksAndRespectsSourceMoves()
    {
        var items = Enumerable.Range(0, 5).Select(i => new ObservableTrack { TrackId = i, Rank = 1 }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(items);
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = item => item.Visible,
            Sort = Comparer<ObservableTrack>.Create(static (left, right) => left.Rank.CompareTo(right.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank).On(ObservableTrack.ObservableKeys.Visible),
        });
        var hiddenId = source.GetEntry(2).Id;
        items[2].Visible = false;
        source.Move(0, 4);
        items[2].Visible = true;
        Assert.That(view.CaptureEntries(), Is.EqualTo(source.CaptureEntries()));
        Assert.That(view.GetEntry(1).Id, Is.EqualTo(hiddenId));
        items[3].Rank = 0;
        items[3].Rank = 1;
        Assert.That(view.CaptureEntries(), Is.EqualTo(source.CaptureEntries()));
    }

    [Test]
    public void DeferredChangesToMultipleItemsAndExplicitRefreshMatchFullProjection()
    {
        var dispatcher = new QueueDispatcher();
        var items = Enumerable.Range(0, 100).Select(i => new ObservableTrack { Rank = i }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(items);
        bool descending = false;
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Sort = Comparer<ObservableTrack>.Create((a, b) => descending ? b.Rank.CompareTo(a.Rank) : a.Rank.CompareTo(b.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank),
            Mode = UiCollectionViewMode.Deferred,
            DeferredDispatcher = dispatcher,
        });
        items[0].Rank = 101;
        items[99].Rank = -1;
        Assert.That(dispatcher.Pending, Is.EqualTo(1));
        dispatcher.Drain();
        Assert.That(view.SequenceEqual(items.OrderBy(item => item.Rank)), Is.True);
        descending = true;
        view.Refresh();
        Assert.That(view.SequenceEqual(items.OrderByDescending(item => item.Rank)), Is.True);
    }

    [Test]
    public void NestedModelPublicationAndMultiModelTransactionKeepProjectionSorted()
    {
        var items = Enumerable.Range(0, 100).Select(i => new ObservableTrack { Rank = i }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(items);
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Sort = Comparer<ObservableTrack>.Create(static (a, b) => a.Rank.CompareTo(b.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank),
        });
        items[0].PropertyChanged += (_, _) => items[99].Rank = -1;
        items[0].Rank = 200;
        Assert.That(view.SequenceEqual(items.OrderBy(item => item.Rank)), Is.True);

        using var tx = new Laveyana.Maui.UI.State.Transactions.UiRamContext().BeginTransaction();
        Assert.That(tx.Set(items[10], ObservableTrack.ObservableKeys.Rank, 500)
            .Set(items[90], ObservableTrack.ObservableKeys.Rank, -500).Commit().Status,
            Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(view.SequenceEqual(items.OrderBy(item => item.Rank)), Is.True);
    }

    [Test]
    public void SeededSingleItemChangesMatchStableFullProjectionAfterEveryEdit()
    {
        var random = new Random(1234);
        var items = Enumerable.Range(0, 256).Select(i => new ObservableTrack { TrackId = i, Rank = i % 7 }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(items);
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = static item => item.Visible,
            Sort = Comparer<ObservableTrack>.Create(static (a, b) => a.Rank.CompareTo(b.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank).On(ObservableTrack.ObservableKeys.Visible),
        });
        for (int i = 0; i < 500; i++)
        {
            var item = items[random.Next(items.Length)];
            if (random.Next(2) == 0) item.Rank = random.Next(20);
            else item.Visible = !item.Visible;
            if (i % 25 == 0) source.Move(random.Next(source.Count), random.Next(source.Count));
            Assert.That(view.CaptureEntries(), Is.EqualTo(source.CaptureEntries()
                .Where(entry => entry.Item.Visible).OrderBy(entry => entry.Item.Rank).ToArray()));
        }
    }

    [Test, Category("Stress")]
    public void HundredThousandItemsInTwoIndependentViewsStayEquivalentAfterEdits()
    {
        const int count = 100_000, edits = 64;
        var random = new Random(807);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var tracks = Enumerable.Range(0, count).Select(i => new ObservableTrack
            { TrackId = i, Rank = i % 1000, Visible = i % 3 != 0 }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(tracks);
        int predicates = 0, comparisons = 0;
        using var ascending = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = item => { predicates++; return item.Visible; },
            Sort = Comparer<ObservableTrack>.Create((a, b) => { comparisons++; return a.Rank.CompareTo(b.Rank); }),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank).On(ObservableTrack.ObservableKeys.Visible),
        });
        using var descending = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = static item => !item.Visible,
            Sort = Comparer<ObservableTrack>.Create(static (a, b) => b.Rank.CompareTo(a.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank).On(ObservableTrack.ObservableKeys.Visible),
        });
        var construction = clock.Elapsed;
        predicates = comparisons = 0;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        clock.Restart();
        for (int i = 0; i < edits; i++)
        {
            var track = tracks[random.Next(count)];
            if (i % 2 == 0) track.Rank += 1001;
            else track.Visible = !track.Visible;
        }
        var elapsed = clock.Elapsed;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.That(predicates, Is.EqualTo(edits));
        Assert.That(comparisons, Is.LessThanOrEqualTo(edits * 18));
        Assert.That(ascending.Select(item => item.TrackId).SequenceEqual(tracks.Where(item => item.Visible)
            .OrderBy(item => item.Rank).Select(item => item.TrackId)), Is.True);
        Assert.That(descending.Select(item => item.TrackId).SequenceEqual(tracks.Where(item => !item.Visible)
            .OrderByDescending(item => item.Rank).Select(item => item.TrackId)), Is.True);
        Assert.That(ascending.Count + descending.Count, Is.EqualTo(count));
        TestContext.WriteLine($"Projection: {count} items, 2 views, construction {construction.TotalMilliseconds:F1} ms; {edits} edits {elapsed.TotalMilliseconds:F1} ms, {allocated / (double)edits:F1} B/edit, {comparisons} ascending comparisons");
        ascending.Dispose();
        descending.Dispose();
        // Mutations after disposal must not invoke the old filters or comparers.
        predicates = comparisons = 0;
        tracks[0].Rank++;
        tracks[0].Visible = !tracks[0].Visible;
        Assert.That(predicates, Is.Zero);
        Assert.That(comparisons, Is.Zero);
    }

    [Test]
    public void ImmutablePagesMatchListAcrossBoundaryEditsAndRetainEveryCapturedVersion()
    {
        var source = new UiObservableCollection<int>(Enumerable.Range(0, 770));
        var entries = source.CaptureEntries();
        var expected = entries.Take(513).ToList();
        var pages = ProjectionEntries<int>.FromArray(expected.ToArray());
        var retained = new List<(ProjectionEntries<int> Pages, UiCollectionEntry<int>[] Expected)>();
        var random = new Random(606);
        for (int i = 0; i < 2500; i++)
        {
            if (i % 31 == 0) retained.Add((pages, expected.ToArray()));
            int index;
            switch (random.Next(3))
            {
                case 0:
                    index = random.Next(expected.Count + 1);
                    var inserted = entries[random.Next(entries.Count)];
                    pages = pages.Insert(index, inserted);
                    expected.Insert(index, inserted);
                    break;
                case 1 when expected.Count > 0:
                    index = random.Next(expected.Count);
                    pages = pages.RemoveAt(index);
                    expected.RemoveAt(index);
                    break;
                case 2 when expected.Count > 0:
                    int old = random.Next(expected.Count), next = random.Next(expected.Count);
                    pages = pages.Move(old, next);
                    var moved = expected[old];
                    expected.RemoveAt(old);
                    expected.Insert(next, moved);
                    break;
            }
            Assert.That(pages.SequenceEqual(expected), Is.True, $"edit {i}");
            Assert.That(pages.Count, Is.EqualTo(expected.Count));
            if (expected.Count > 0)
            {
                index = random.Next(expected.Count);
                Assert.That(pages[index], Is.EqualTo(expected[index]));
            }
        }
        foreach (var snapshot in retained)
            Assert.That(snapshot.Pages.SequenceEqual(snapshot.Expected), Is.True);
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = pages[-1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = pages[pages.Count]);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(255)]
    [TestCase(256)]
    [TestCase(257)]
    [TestCase(512)]
    public void PageBoundaryAppendPrependRemoveAndMovePreserveSnapshots(int count)
    {
        var source = new UiObservableCollection<int>(Enumerable.Range(0, count + 1));
        var original = source.CaptureEntries().Take(count).ToArray();
        var pages = ProjectionEntries<int>.FromArray(original);
        var extra = source.GetEntry(count);
        var appended = pages.Insert(count, extra);
        Assert.That(appended.SequenceEqual(original.Append(extra)), Is.True);
        Assert.That(appended.RemoveAt(count).SequenceEqual(original), Is.True);
        var prepended = pages.Insert(0, extra);
        Assert.That(prepended.SequenceEqual(original.Prepend(extra)), Is.True);
        Assert.That(prepended.RemoveAt(0).SequenceEqual(original), Is.True);
        Assert.That(appended.Move(count, 0).SequenceEqual(prepended), Is.True);
        Assert.That(prepended.Move(0, count).SequenceEqual(appended), Is.True);
        Assert.That(pages.SequenceEqual(original), Is.True);
    }

    [Test]
    public void ProjectionSnapshotsAndEnumeratorsKeepOldOrderAcrossMovesAndVisibilityEdits()
    {
        var items = Enumerable.Range(0, 1025).Select(i => new ObservableTrack { TrackId = i, Rank = i }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(items);
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = static item => item.Visible,
            Sort = Comparer<ObservableTrack>.Create(static (a, b) => a.Rank.CompareTo(b.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank).On(ObservableTrack.ObservableKeys.Visible),
        });
        var snapshot = view.CaptureEntries();
        var ids = snapshot.Select(entry => entry.Id).ToArray();
        using var iterator = view.GetEnumerator();
        items[256].Rank = 2000;
        items[511].Visible = false;
        items[512].Rank = -1;
        items[511].Visible = true;
        Assert.That(view.CaptureEntries().SequenceEqual(source.CaptureEntries().OrderBy(entry => entry.Item.Rank)), Is.True);
        Assert.That(snapshot.Select(entry => entry.Id), Is.EqualTo(ids));
        var traversed = new List<int>();
        while (iterator.MoveNext()) traversed.Add(iterator.Current.TrackId);
        Assert.That(traversed, Is.EqualTo(Enumerable.Range(0, items.Length)));
        source.Move(0, source.Count - 1);
        items[0].Rank = -2;
        Assert.That(view.CaptureEntries().SequenceEqual(source.CaptureEntries().OrderBy(entry => entry.Item.Rank)), Is.True);
        var copied = new ObservableTrack[view.Count + 2];
        ((ICollection)view).CopyTo(copied, 1);
        Assert.That(copied.Skip(1).Take(view.Count), Is.EqualTo(view));
    }

    [Test]
    public void MixedMembershipAndPropertyEditsRebuildThePositionIndexWithoutLosingOccurrences()
    {
        var random = new Random(607);
        var items = Enumerable.Range(0, 620).Select(i => new ObservableTrack
            { TrackId = i, Rank = i % 23, Visible = i % 7 != 0 }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(items);
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Filter = static item => item.Visible,
            Sort = Comparer<ObservableTrack>.Create(static (a, b) => a.Rank.CompareTo(b.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank)
                .On(ObservableTrack.ObservableKeys.Visible),
        });
        var old = view.CaptureEntries();
        var oldIds = old.Select(entry => entry.Id).ToArray();
        var replay = old.ToList();
        view.BatchChanged += (_, batch) =>
        {
            if (batch.IsReset) { replay = view.CaptureEntries().ToList(); return; }
            foreach (var change in batch.Changes)
            {
                if (change.OldEntries.Count != 0)
                {
                    Assert.That(replay.Skip(change.OldIndex).Take(change.OldEntries.Count)
                        .Select(entry => entry.Id), Is.EqualTo(change.OldEntries.Select(entry => entry.Id)));
                    replay.RemoveRange(change.OldIndex, change.OldEntries.Count);
                }
                if (change.NewEntries.Count != 0)
                    replay.InsertRange(change.NewIndex, change.NewEntries);
            }
            Assert.That(replay.SequenceEqual(view.CaptureEntries()), Is.True);
        };
        for (int i = 0; i < 300; i++)
        {
            var selected = items[random.Next(items.Length)];
            switch (i % 6)
            {
                case 0: source.Insert(random.Next(source.Count + 1), selected); break;
                case 1: selected.Rank = random.Next(60); break;
                case 2: source.RemoveAt(random.Next(source.Count)); break;
                case 3: selected.Visible = !selected.Visible; break;
                case 4: source[random.Next(source.Count)] = selected; break;
                case 5: source.Move(random.Next(source.Count), random.Next(source.Count)); break;
            }
            Assert.That(view.CaptureEntries().SequenceEqual(source.CaptureEntries()
                .Where(entry => entry.Item.Visible).OrderBy(entry => entry.Item.Rank)), Is.True, $"edit {i}");
            Assert.That(replay.SequenceEqual(view.CaptureEntries()), Is.True);
        }
        Assert.That(old.Select(entry => entry.Id), Is.EqualTo(oldIds));
    }

    [Test, Category("Stress")]
    public void LocalMovesInHundredThousandEntriesDoNotAllocateAFullProjectionPerEdit()
    {
        const int count = 100_000, edits = 128;
        var items = Enumerable.Range(0, count).Select(i => new ObservableTrack { TrackId = i, Rank = i * 2 }).ToArray();
        var source = new UiObservableCollection<ObservableTrack>(items);
        using var view = new UiCollectionView<ObservableTrack>(source, new()
        {
            Sort = Comparer<ObservableTrack>.Create(static (a, b) => a.Rank.CompareTo(b.Rank)),
            Dependencies = new UiCollectionDependencies().On(ObservableTrack.ObservableKeys.Rank),
        });
        var item = items[50_000];
        item.Rank += 3;
        item.Rank -= 3;
        var snapshot = view.CaptureEntries();
        long revision = view.Revision;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < edits; i++) item.Rank += i % 2 == 0 ? 3 : -3;
        var elapsed = clock.Elapsed;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(view.Revision - revision, Is.EqualTo(edits));
        Assert.That(view.CaptureEntries().SequenceEqual(snapshot), Is.True);
        // A 100k-entry full copy alone would exceed 300 MB across these edits.
        // Leave a generous budget for page directories, state commits and notifications.
        Assert.That(allocated / edits, Is.LessThan(128 * 1024L));
        TestContext.WriteLine($"Local projection moves: {count} entries, {edits} edits, {elapsed.TotalMilliseconds:F2} ms, {allocated / (double)edits:F1} B/edit");
    }

    private sealed class QueueDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> _callbacks = new();
        internal int Pending => _callbacks.Count;
        internal bool AcceptsWork { get; set; } = true;
        public bool IsDispatchRequired { get; set; }

        public bool TryDispatch(Action callback)
        {
            if (!AcceptsWork) return false;
            _callbacks.Enqueue(callback);
            return true;
        }

        internal void Drain()
        {
            while (_callbacks.TryDequeue(out var callback)) callback();
        }
    }
}

[ObservableObject]
internal sealed partial class ObservableTrack
{
    internal int TrackId { get; init; }

    [Observable] public partial string? Note { get; set; }
    [Observable] public partial int Rank { get; set; }
    [Observable] public partial bool Visible { get; set; } = true;
}
