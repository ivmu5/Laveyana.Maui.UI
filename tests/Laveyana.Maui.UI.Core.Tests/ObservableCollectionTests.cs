using System.Collections;
using System.Collections.Specialized;
using System.Diagnostics;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Collections;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class ObservableCollectionTests
{
    [Test]
    public void ImplementsTypedAndUntypedListContracts()
    {
        IList list = new UiObservableCollection<string?>();
        Assert.That(list.Add(null), Is.Zero);
        list.Add("b");
        list.Insert(1, "a");
        Assert.That(list.Contains(null), Is.True);
        Assert.That(list.Contains(7), Is.False);
        Assert.Throws<ArgumentException>(() => list.Add(7));
        list[0] = "start";
        list.Remove(7);
        list.Remove("b");

        var to = new object?[3];
        list.CopyTo(to, 1);
        Assert.That(to, Is.EqualTo(new object?[] { null, "start", "a" }));
        Assert.That(((IEnumerable<string?>)list).ToArray(), Is.EqualTo(new[] { "start", "a" }));

        Assert.That(((IReadOnlyList<string?>)list)[1], Is.EqualTo("a"));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.RemoveAt(list.Count));
    }

    [Test]
    public void NestedRangesAndMovesCommitOneReplayableChangeSet()
    {
        var source = new UiObservableCollection<int>([0, 1, 2, 3, 4]);
        var mirror = source.CaptureEntries().ToList();
        var properties = new List<string?>();
        var standard = new List<NotifyCollectionChangedAction>();
        var batches = new List<UiCollectionChangeSet<int>>();
        source.PropertyChanged += (_, args) => properties.Add(args.PropertyName);
        source.CollectionChanged += (_, args) => standard.Add(args.Action);
        source.BatchChanged += (_, change) => batches.Add(change);

        using (source.BeginUpdate())
        {
            source.InsertRange(1, [6, 7, 8]);
            using (source.BeginUpdate())
            {
                source.MoveRange(1, 2, 4);
                source.RemoveRange(0, 2);
            }
            source[4] = 9;
            Assert.That(source.Revision, Is.Zero);
            Assert.That(batches, Is.Empty);
        }

        Assert.That(source, Is.EqualTo(new[] { 1, 2, 6, 7, 9, 4 }));
        Assert.That(source.Revision, Is.EqualTo(1));
        Assert.That(properties, Is.EqualTo(new[] { "Count", "Item[]" }));
        Assert.That(standard, Is.EqualTo(new[] { NotifyCollectionChangedAction.Reset }));
        var batch = batches.Single();
        Assert.That(batch.IsReset, Is.False);
        Assert.That((batch.OldCount, batch.NewCount), Is.EqualTo((5, 6)));
        Replay(mirror, batch);
        Assert.That(mirror, Is.EqualTo(source.CaptureEntries()));
    }

    [Test]
    public void StandardRangeNotificationsAreOptInAndSingleMovePreservesIdentity()
    {
        var range = new UiObservableCollection<int>(notifications: UiCollectionNotificationMode.Range);
        var standard = new List<NotifyCollectionChangedEventArgs>();
        range.CollectionChanged += (_, args) => standard.Add(args);
        range.AddRange([11, 12, 13]);
        var id = range.GetEntry(0).Id;
        range.Move(0, 2);

        Assert.That(standard[0].NewItems, Is.EqualTo(new[] { 11, 12, 13 }));
        Assert.That(standard[0].NewStartingIndex, Is.Zero);
        Assert.That(standard[1].Action, Is.EqualTo(NotifyCollectionChangedAction.Move));
        Assert.That(standard[1].OldStartingIndex, Is.Zero);
        Assert.That(standard[1].NewStartingIndex, Is.EqualTo(2));
        Assert.That(range.IndexOfEntry(id), Is.EqualTo(2));
        Assert.That(new UiObservableCollection<int>([11]).IndexOfEntry(id), Is.EqualTo(-1));
    }

    [Test]
    public void RangeReplacementPreservesOccurrencesAndSkipsAnUnchangedRange()
    {
        var source = new UiObservableCollection<int>([1, 2, 3], notifications: UiCollectionNotificationMode.Range);
        var identities = source.CaptureEntries().Select(entry => entry.Id).ToArray();
        var events = new List<NotifyCollectionChangedEventArgs>();
        source.CollectionChanged += (_, change) => events.Add(change);

        source.ReplaceRange(1, [4, 5]);
        source.ReplaceRange(1, [4, 5]);
        Assert.Throws<ArgumentOutOfRangeException>(() => source.ReplaceRange(2, [6, 7]));

        Assert.That(source, Is.EqualTo(new[] { 1, 4, 5 }));
        Assert.That(source.CaptureEntries().Select(entry => entry.Id), Is.EqualTo(identities));
        Assert.That(events.Single().OldItems, Is.EqualTo(new[] { 2, 3 }));
        Assert.That(events.Single().NewItems, Is.EqualTo(new[] { 4, 5 }));
        Assert.That(source.Revision, Is.EqualTo(1));
    }

    [Test]
    public void SynchronizeMatchesDuplicateKeysInOrderAndReplacesTheirReferences()
    {
        var first = new TrackRow(1, "first");
        var second = new TrackRow(1, "second");
        var third = new TrackRow(2, "third");
        var collection = new UiObservableCollection<TrackRow>([first, second, third]);
        var original = collection.CaptureEntries();
        var replacement = new TrackRow(1, "first");
        var batches = new List<UiCollectionChangeSet<TrackRow>>();
        collection.BatchChanged += (_, batch) => batches.Add(batch);

        collection.Synchronize([third, replacement, second, second], row => row.TrackId);

        Assert.That(collection.GetEntry(0).Id, Is.EqualTo(original[2].Id));
        Assert.That(collection.GetEntry(1).Id, Is.EqualTo(original[0].Id));
        Assert.That(collection.GetEntry(2).Id, Is.EqualTo(original[1].Id));
        Assert.That(collection.GetEntry(3).Id, Is.Not.EqualTo(original[1].Id));
        Assert.That(collection[1], Is.SameAs(replacement));
        Assert.That(batches.Single().Changes.Select(change => change.Action),
            Does.Contain(NotifyCollectionChangedAction.Move).And.Contain(NotifyCollectionChangedAction.Replace));

        collection.Synchronize(collection, row => row.TrackId);
        Assert.That(batches, Has.Count.EqualTo(1));
    }

    [Test]
    public void OversizedBatchesInvalidateOnceAndTheFollowingRevisionHasDetails()
    {
        var collection = new UiObservableCollection<int>(detailLimit: 3);
        var changes = new List<UiCollectionChangeSet<int>>();
        collection.BatchChanged += (_, batch) => changes.Add(batch);
        using (collection.BeginUpdate())
        {
            collection.Add(1);
            collection.AddRange([2, 3, 4]);
            collection.Add(5);
        }
        collection.Add(6);

        Assert.That(changes, Has.Count.EqualTo(2));
        Assert.That(changes[0].IsReset, Is.True);
        Assert.That(changes[0].Changes, Is.Empty);
        Assert.That(changes[1].IsReset, Is.False);
        Assert.That(changes[1].Changes.Single().NewIndex, Is.EqualTo(5));
        Assert.That(collection, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6 }));
    }

    [Test]
    public void FailedPlanningAndReentrantEditsLeaveTheCollectionConsistent()
    {
        var collection = new UiObservableCollection<int>([1, 2]);
        var initial = collection.CaptureEntries();

        IEnumerable<int> FailAfterFirst()
        {
            yield return 4;
            throw new InvalidOperationException("enumerator failed");
        }

        Assert.Throws<InvalidOperationException>(() => collection.AddRange(FailAfterFirst()));
        Assert.Throws<InvalidOperationException>(() => collection.Synchronize([2, 3], value =>
        {
            if (value == 3) collection.Add(4);
            return value;
        }));
        Assert.That(collection.CaptureEntries(), Is.EqualTo(initial));
        Assert.That(collection.Revision, Is.Zero);

        var revisions = new List<long>();
        collection.CollectionChanged += (_, _) => collection.Add(9);
        collection.BatchChanged += (_, batch) => revisions.Add(batch.Revision);
        var failure = Assert.Throws<AggregateException>(() => collection.Add(3));
        Assert.That(failure!.InnerExceptions.Single(), Is.TypeOf<InvalidOperationException>());
        Assert.That(collection, Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(revisions, Is.EqualTo(new[] { 1L }));
    }

    [Test]
    public void RandomizedSynchronizeDiffsReplayToTheCommittedOrder()
    {
        var random = new Random(421);
        var source = new UiObservableCollection<TrackRow>();
        var mirror = new List<UiCollectionEntry<TrackRow>>();
        source.BatchChanged += (_, batch) =>
        {
            if (batch.IsReset) mirror = source.CaptureEntries().ToList();
            else Replay(mirror, batch);
        };

        for (int step = 0; step < 400; step++)
        {
            var next = Enumerable.Range(0, random.Next(0, 35))
                .Select(index => new TrackRow(random.Next(0, 10), $"{step}/{index}")).ToArray();
            source.Synchronize(next, static row => row.TrackId);
            Assert.That(mirror, Is.EqualTo(source.CaptureEntries()));
            Assert.That(source, Is.EqualTo(next));
        }
    }

    [Test]
    public void GeneratedOwnedCollectionsAreInitializedPerInstance()
    {
        var model = new GeneratedQueue();
        var other = new GeneratedQueue();
        Assert.That(model.Items, Is.SameAs(model.Items));
        Assert.That(model.Items, Is.Not.SameAs(other.Items));
        Assert.That(model.Preset, Is.EqualTo(new[] { 42 }));
        model.Items.Add(7);
        Assert.That(other.Items, Is.Empty);
        Assert.That(GeneratedQueue.ObservableProperties.Single(info => info.Name == "Items").Kind, Is.EqualTo(UiObservablePropertyKind.Collection));
    }

    [TestCase(100)]
    [TestCase(1_000)]
    [TestCase(10_000)]
    [TestCase(100_000)]
    public void FilterSortAndSynchronizeMatchLinqAtScale(int count)
    {
        var initial = Enumerable.Range(0, count).Select(i => new RankedRow(i, i % 7)).ToArray();
        long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        var source = new UiObservableCollection<RankedRow>();
        using var view = new UiCollectionView<RankedRow>(source, new()
        {
            Filter = static item => (item.Id & 1) == 0,
            Sort = Comparer<RankedRow>.Create(static (left, right) => left.Rank.CompareTo(right.Rank)),
        });
        source.AddRange(initial);
        var anchor = view.GetEntry(0).Id;
        var reversed = initial.Reverse().ToArray();
        source.Synchronize(reversed, static item => item.Id);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        timer.Stop();

        var expected = reversed.Where(item => (item.Id & 1) == 0).OrderBy(item => item.Rank).ToArray();
        Assert.That(view.SequenceEqual(expected), Is.True);
        Assert.That(view[view.IndexOfEntry(anchor)], Is.EqualTo(initial[0]));
        Assert.That(source.Revision, Is.EqualTo(2));
        Assert.That(view.Revision, Is.EqualTo(2));
        TestContext.WriteLine($"{count:N0} items, add and resynchronize filtered view: {timer.Elapsed.TotalMilliseconds:F2} ms, {bytes:N0} allocated bytes.");
    }

    private static void Replay<T>(List<UiCollectionEntry<T>> entries, UiCollectionChangeSet<T> batch)
    {
        Assert.That(entries, Has.Count.EqualTo(batch.OldCount));
        foreach (var change in batch.Changes)
        {
            if (change.OldEntries.Count > 0)
            {
                Assert.That(entries.GetRange(change.OldIndex, change.OldEntries.Count), Is.EqualTo(change.OldEntries));
                entries.RemoveRange(change.OldIndex, change.OldEntries.Count);
            }
            if (change.NewEntries.Count > 0) entries.InsertRange(change.NewIndex, change.NewEntries);
        }
        Assert.That(entries, Has.Count.EqualTo(batch.NewCount));
    }

    private sealed record TrackRow(int TrackId, string Label);
    private readonly record struct RankedRow(int Id, int Rank);
}

[ObservableObject]
internal sealed partial class GeneratedQueue
{
    [ObservableCollection] public partial UiObservableCollection<int> Items { get; }
    [ObservableCollection] public partial UiObservableCollection<int> Preset { get; } = new([42]);
}
