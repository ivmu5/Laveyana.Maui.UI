using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Collections;
using Laveyana.Maui.UI.State.Transactions;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class RamTransactionTests
{
    [Test]
    public void FirstNotificationSeesTheEntireCommitAndTheAnchorsSurvive()
    {
        var context = new UiRamContext();
        var first = new TransactionTrack();
        var second = new TransactionTrack();
        var queue = new UiObservableCollection<TransactionTrack>([first, second]);
        var anchor = queue.GetEntry(0).Id;
        using var view = new UiCollectionView<TransactionTrack>(queue, new()
        {
            Filter = track => track.Level >= 2,
            Dependencies = new UiCollectionDependencies().On(TransactionTrack.ObservableKeys.Level),
        });
        var notifications = new List<(long Revision, int First, int Second, UiCollectionEntryId Leading, int QueueCount)>();
        ((IObservableState)first).PropertyChanged += (_, _) => notifications.Add(context.Capture(() =>
            (context.Revision,
                ((IObservableState)first).CaptureSnapshot().Get(TransactionTrack.ObservableKeys.Double),
                ((IObservableState)second).CaptureSnapshot().Get(TransactionTrack.ObservableKeys.Level),
                queue.CaptureEntries()[0].Id,
                queue.Count)));

        using var transaction = context.BeginTransaction();
        transaction.Set(first, TransactionTrack.ObservableKeys.Level, 4)
            .Set(second, TransactionTrack.ObservableKeys.Level, 6)
            .Edit(queue, draft =>
            {
                draft.Move(0, 1);
                draft.Add(new TransactionTrack { Level = 3 });
            })
            .Validate(() => first.Double == 8 && second.Level == 6 && queue.Count == 3, "The candidate is incomplete.");

        Assert.That(first.Level, Is.EqualTo(1));
        Assert.That(queue.Count, Is.EqualTo(2));
        var result = transaction.Commit();

        Assert.That(result.Status, Is.EqualTo(UiResultStatus.Succeeded), result.Error?.Message);
        Assert.That(result.Value.ObserverFailures, Is.Empty);
        Assert.That(notifications, Has.Count.EqualTo(2));
        Assert.That(notifications, Has.All.EqualTo((1L, 8, 6, queue.GetEntry(0).Id, 3)));
        Assert.That(queue.IndexOfEntry(anchor), Is.EqualTo(1));
        Assert.That(view.IndexOfEntry(anchor), Is.EqualTo(1));
        Assert.That(view.Count, Is.EqualTo(3));
    }

    [TestCase(true, "transaction.prepare")]
    [TestCase(false, "transaction.rejected")]
    public void RollbackRestoresFieldsComputedValuesAndCollectionWithoutEvents(bool throwInComputed, string code)
    {
        var context = new UiRamContext();
        var first = new TransactionTrack();
        var second = new TransactionTrack();
        var source = new UiObservableCollection<int>([1, 2]);
        var initial = source.CaptureEntries();
        int notifications = 0;
        ((IObservableState)first).PropertyChanged += (_, _) => notifications++;
        ((IObservableState)second).PropertyChanged += (_, _) => notifications++;
        source.BatchChanged += (_, _) => notifications++;
        var snapshot = ((IObservableState)first).CaptureSnapshot();
        using var transaction = context.BeginTransaction();
        transaction.Set(first, TransactionTrack.ObservableKeys.Level, 20)
            .Set(second, TransactionTrack.ObservableKeys.Level, throwInComputed ? -1 : 7)
            .Edit(source, draft => draft.ReplaceRange(0, [8, 9]))
            .Validate(() => false, "Cannot commit.");

        var result = transaction.Commit();

        Assert.That(result.Error?.Code, Is.EqualTo(code));
        Assert.That(context.Revision, Is.Zero);
        Assert.That(source.Revision, Is.Zero);
        Assert.That(source.CaptureEntries(), Is.EqualTo(initial));
        Assert.That(((IObservableState)first).CaptureSnapshot(), Is.SameAs(snapshot));
        Assert.That(first.Level, Is.EqualTo(1));
        Assert.That(first.Double, Is.EqualTo(2));
        Assert.That(second.Double, Is.EqualTo(2));
        Assert.That(notifications, Is.Zero);
        first.Level = 3;
        Assert.That(first.Double, Is.EqualTo(6));
        Assert.That(notifications, Is.EqualTo(2));
    }

    [Test]
    public void RevisionConflictRejectsAllStagedParticipantsAndReadCaptureBlocksCommit()
    {
        var context = new UiRamContext();
        var model = new TransactionTrack();
        var source = new UiObservableCollection<int>([1]);
        using var transaction = context.BeginTransaction();
        transaction.Set(model, TransactionTrack.ObservableKeys.Level, 7).Edit(source, draft => draft.Add(2));

        Assert.That(context.Capture(() => transaction.Commit().Error?.Code), Is.EqualTo("transaction.busy"));
        source.Add(3);
        Assert.That(transaction.Commit().Error?.Code, Is.EqualTo("transaction.conflict"));
        Assert.That(model.Level, Is.EqualTo(1));
        Assert.That(source, Is.EqualTo(new[] { 1, 3 }));
        Assert.That(context.Revision, Is.Zero);
    }

    [Test]
    public void DiscardedAndFailedDraftEditsNeverModifyTheSource()
    {
        var context = new UiRamContext();
        var model = new TransactionTrack();
        var source = new UiObservableCollection<int>([1]);
        var transaction = context.BeginTransaction();
        transaction.Set(model, TransactionTrack.ObservableKeys.Level, 2).Edit(source, draft => draft.Add(3));
        Assert.Throws<InvalidOperationException>(() => transaction.Edit(source, draft =>
        {
            draft.Add(4);
            throw new InvalidOperationException();
        }));
        Assert.That(source, Is.EqualTo(new[] { 1 }));
        transaction.Dispose();
        Assert.That(model.Level, Is.EqualTo(1));
        Assert.That(source.Revision, Is.Zero);
        Assert.Throws<ObjectDisposedException>(() => transaction.Commit());
    }

    [Test]
    public void ObserverFailureDoesNotRollBackOrReorderAnotherParticipant()
    {
        var context = new UiRamContext();
        var first = new TransactionTrack();
        var second = new TransactionTrack();
        var observed = new List<long>();
        using var subscription = ((IObservableState)second).Subscribe(batch => observed.Add(batch.Snapshot.Revision));
        ((IObservableState)first).PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(first.Level)) second.Level = 42;
        };
        using var transaction = context.BeginTransaction();

        var outcome = transaction.Set(first, TransactionTrack.ObservableKeys.Level, 2)
            .Set(second, TransactionTrack.ObservableKeys.Level, 3).Commit();

        Assert.That(outcome.Value.ObserverFailures.Single(), Is.TypeOf<InvalidOperationException>());
        Assert.That(second.Level, Is.EqualTo(3));
        Assert.That(observed, Is.EqualTo(new[] { 1L }));
        second.Level = 5;
        Assert.That(observed, Is.EqualTo(new[] { 1L, 2L }));
    }

    [Test]
    public void KeysMustBelongToWritablePropertiesAndNoOpCommitsDoNotAdvance()
    {
        var context = new UiRamContext();
        var model = new TransactionTrack();
        using var transaction = context.BeginTransaction();
        Assert.Throws<ArgumentException>(() => transaction.Set(model, new UiKey<int>("Level"), 3));
        Assert.Throws<ArgumentException>(() => transaction.Set(model, TransactionTrack.ObservableKeys.Double, 3));

        var commit = transaction.Set(model, TransactionTrack.ObservableKeys.Level, 8)
            .Set(model, TransactionTrack.ObservableKeys.Level, 1).Commit();
        Assert.That(commit.Value.Revision, Is.Zero);
        Assert.That(((IObservableState)model).Revision, Is.Zero);
    }
}

[ObservableObject]
internal sealed partial class TransactionTrack
{
    [Observable] public partial int Level { get; set; } = 1;

    [Computed(nameof(Compute), nameof(Level))]
    public partial int Double { get; }

    private int Compute() => Level >= 0 ? Level * 2 : throw new InvalidOperationException("Negative level.");
}
