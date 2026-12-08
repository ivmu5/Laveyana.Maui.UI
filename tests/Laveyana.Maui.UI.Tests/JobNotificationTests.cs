using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Notifications;
using Laveyana.Maui.UI.Scheduling;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture, NonParallelizable]
public sealed class JobNotificationTests
{
    [Test]
    public void ReusesUnchangedActionsAndRetiresReplacedActions()
    {
        WithHost((root, host, _) =>
        {
            host.SetReducedMotion(true);
            var card = host.ShowNotification("Import", "Running", running: true);
            int calls = 0;
            Action originalAction = () => calls++;
            UiNotificationAction[] first = [new("Cancel import", originalAction)];
            UiNotificationAction[] equivalent = [new("Cancel import", originalAction)];
            card.Update("Running", .5, first);
            var original = Descendants<Button>(root).Single(button => button.Text == "Cancel import");
            card.Update("Running", .5, equivalent);

            const int updates = 512;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < updates; i++) card.Update("Running", .5, equivalent);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            TestContext.Progress.WriteLine($"Notification action allocations for {updates} identical updates: {allocated} bytes");
            Assert.That(Descendants<Button>(root).Single(button => button.Text == "Cancel import"), Is.SameAs(original));
            ((IButton)original).Clicked();
            Assert.That(calls, Is.EqualTo(1));

            equivalent[0] = new("Cancel import", () => calls += 10);
            card.Update("Running", .5, equivalent);
            ((IButton)original).Clicked();
            Click(root, "Cancel import");
            Assert.That(calls, Is.EqualTo(11), "Only the new callback should run after the caller replaces an action.");

            var replacement = Descendants<Button>(root).Single(button => button.Text == "Cancel import");
            card.Update("Clearing actions", null, []);
            Assert.That(Descendants<Button>(root).Any(button => button.Text == "Cancel import"), Is.False);
            ((IButton)replacement).Clicked();
            Assert.That(calls, Is.EqualTo(11));

            card.Complete("Imported", "Done", [new("Open report", () => calls += 100)], retain: true);
            Click(root, "Open report");
            Assert.That(calls, Is.EqualTo(111));
        });
    }

    [Test]
    public void ReordersAndShrinksMutableActionsAndReleasesButtonsWhenCleared()
    {
        WithHost((root, host, _) =>
        {
            host.SetReducedMotion(true);
            var card = host.ShowNotification("Import", "Running", running: true);
            var invoked = new List<string>();
            var actions = new List<UiNotificationAction>
            {
                new("Pause import", () => invoked.Add("pause")),
                new("Cancel import", () => invoked.Add("cancel"))
            };
            card.Update("Running", .5, actions);
            var oldButtons = Descendants<Button>(card.Card).Where(button => button.Text.EndsWith("import", StringComparison.Ordinal)).ToArray();
            actions.Reverse();
            card.Update("Running", .5, actions);
            var reversed = Descendants<Button>(card.Card).Where(button => button.Text.EndsWith("import", StringComparison.Ordinal)).ToArray();
            Assert.That(reversed.Select(button => button.Text), Is.EqualTo(new[] { "Cancel import", "Pause import" }));
            foreach (var button in oldButtons) ((IButton)button).Clicked();
            ((IButton)reversed[0]).Clicked();
            actions.RemoveAt(0);
            card.Update("Running", .5, actions);
            var survivor = Descendants<Button>(card.Card).Single(button => button.Text == "Pause import");
            host.ClearNotifications();
            ((IButton)survivor).Clicked();
            Assert.That(Descendants<Button>(card.Card).Any(button => button.Text == "Pause import"), Is.False);
            Assert.That(invoked, Is.EqualTo(new[] { "cancel" }));
        });
    }

    [Test]
    public void FailedCompletionActionFactoryPreservesRunningActionsAndCanBeRetried()
    {
        bool fail = true;
        var style = new UiNotificationStyle
        {
            Button = text => text == "Open log" && fail
                ? throw new InvalidOperationException("Action style unavailable.")
                : new Button { Text = text }
        };
        WithHost((root, host, _) =>
        {
            host.SetReducedMotion(true);
            var card = host.ShowNotification("Import", "Running", running: true);
            int calls = 0;
            card.Update("Running", .5, [new("Cancel import", () => calls++)]);
            UiNotificationAction[] result = [new("Open log", () => calls += 10)];
            Assert.Throws<InvalidOperationException>(() => card.Complete("Done", "Saved", result));
            Assert.That(card.IsRunning, Is.True);
            Click(root, "Cancel import");
            fail = false;
            card.Complete("Done", "Saved", result);
            Click(root, "Open log");
            Assert.That(calls, Is.EqualTo(11));
            Assert.That(host.GetUsage().Running, Is.Zero);
        }, style: style);
    }

    [Test]
    public void SamplesOneCardPerJobAndCompletesACompactedJobInPlace()
    {
        WithHost((root, host, dispatcher) =>
        {
            var jobs = host.ObserveJobs(new() { MaximumActive = 1 });
            var job = new UiJobHandle<int>(new object(), []);
            var next = new UiJobHandle<int>(new object(), []);
            job.StartAttempt(1);
            job.Shift(UiJobStatus.Running);
            Assert.That(jobs.TryTrack(job, "Import"), Is.True);
            Assert.That(jobs.TryTrack(job, "Duplicate"), Is.True);
            Assert.That(jobs.TryTrack(next, "Export"), Is.False);
            Assert.That(jobs.ActiveCount, Is.EqualTo(1));
            Assert.That(jobs.RejectedTrackingAttempts, Is.EqualTo(1));
            var expanded = Stack(root, 90);
            var compact = Stack(root, 89);
            var card = expanded.Children.OfType<Border>().Single();
            var timer = dispatcher.Timers.Single(timer => timer.IsRepeating);
            Assert.That(timer.Interval, Is.EqualTo(TimeSpan.FromMilliseconds(150)));

            job.SetProgress(.4);
            job.SetProgress(.65);
            Assert.That(Text(card), Does.Not.Contain(.65.ToString("P0")));
            timer.Fire();
            Assert.That(Text(card), Does.Contain(.65.ToString("P0")));

            job.StartAttempt(2);
            job.Shift(UiJobStatus.WaitingForRetry);
            timer.Fire();
            Assert.That(Text(card), Does.Not.Contain(.65.ToString("P0")));
            dispatcher.Timers.Single(timer => !timer.IsRepeating).Fire();
            FinishFrames(host, 1);
            Assert.That(compact.Children.OfType<Border>().Single(), Is.SameAs(card));

            job.Complete(UiResult<int>.Success(1));
            timer.Fire();
            FinishFrames(host, 3);
            Assert.That(expanded.Children.OfType<Border>().Single(), Is.SameAs(card));
            Assert.That(Text(card), Does.Contain("Completed"));
            Assert.That(timer.IsRunning, Is.False);
            dispatcher.Timers.Single(item => !item.IsRepeating).Fire();
            FinishFrames(host, 5);
            Assert.That(compact.Children.OfType<Border>().Single(), Is.SameAs(card));
            Assert.That(jobs.TryTrack(job, "Duplicate completed"), Is.True);
            Assert.That(jobs.TryTrack(next, "Export"), Is.True);
            Assert.That(jobs.ActiveCount, Is.EqualTo(1));
            Assert.That(jobs.RejectedTrackingAttempts, Is.EqualTo(1));
            next.Complete(UiResult<int>.Failure(new("disk.full", "The disk is full.")));
            timer.Fire();
            Assert.That(Text(expanded), Does.Contain("The disk is full."));
            host.Dispose();
            Assert.That(dispatcher.Timers, Has.All.Matches<ManualTimer>(item => !item.IsRunning && !item.HasSubscribers));
        });
    }

    [Test]
    public void PauseResumeAndCancelActionsOperateOnTheHandle()
    {
        WithHost((root, host, dispatcher) =>
        {
            var job = new UiJobHandle<bool>(new object(), []);
            var jobs = host.ObserveJobs();
            Assert.That(jobs.TryTrack(job, "Analyze"), Is.True);
            var card = Stack(root, 90).Children.OfType<Border>().Single();
            var timer = dispatcher.Timers.Single(item => item.IsRepeating);

            Click(card, "Pause");
            Assert.That(job.PauseTask, Is.Not.Null);
            timer.Fire();
            Click(card, "Resume");
            Assert.That(job.PauseTask, Is.Null);
            Click(card, "Cancel");
            Assert.That(job.Token.IsCancellationRequested, Is.True);
            timer.Fire();
            Assert.That(Text(card), Does.Contain("Cancelling"));
            job.Complete(UiResult<bool>.Cancelled());
            timer.Fire();
            Assert.That(Text(card), Does.Contain("Cancelled"));
            Assert.That(timer.IsRunning, Is.False);
        });
    }

    [TestCase(UiNotificationCorner.TopRight)]
    [TestCase(UiNotificationCorner.BottomLeft)]
    public void CompactAndExpandedCardsOccupyDistinctAreasAfterResize(UiNotificationCorner corner)
    {
        WithHost((root, host, dispatcher) =>
        {
            host.SetNotificationPosition(corner);
            var jobs = host.ObserveJobs();
            Assert.That(jobs.TryTrack(new UiJobHandle<bool>(new object(), []), "Prepare"), Is.True);
            dispatcher.Timers.Single(item => !item.IsRepeating).Fire();
            FinishFrames(host, 1);
            host.ShowNotification("Saved", "Changes saved");
            var expanded = root.Children.OfType<ScrollView>().Single(view => view.ZIndex == 90);
            var rail = root.Children.OfType<ScrollView>().Single(view => view.ZIndex == 89);

            ((IView)root).Arrange(new Rect(0, 0, 360, 720));
            Assert.That(expanded.VerticalOptions, Is.Not.EqualTo(rail.VerticalOptions));
            Assert.That(expanded.MaximumHeightRequest + rail.MaximumHeightRequest, Is.LessThan(720));
            ((IView)root).Arrange(new Rect(0, 0, 860, 400));
            Assert.That(expanded.VerticalOptions, Is.EqualTo(rail.VerticalOptions));
            Assert.That(expanded.Margin.Right, Is.GreaterThanOrEqualTo(rail.Margin.Right + rail.WidthRequest));
        });
    }

    [Test]
    public void CardLimitsNeverEvictRunningOperationsAndPreferImportantTerminalResults()
    {
        WithHost((root, host, dispatcher) =>
        {
            host.SetReducedMotion(true);
            Assert.That(host.TryShowNotification("First", "", out var first, running: true), Is.True);
            Assert.That(host.TryShowNotification("Second", "", out var second, running: true), Is.True);
            Assert.That(host.TryShowNotification("Rejected", "", out var refused, running: true), Is.False);
            Assert.That(refused, Is.Null);
            Assert.Throws<InvalidOperationException>(() => host.ShowNotification("Over capacity", "", running: true));
            Assert.That(host.TryShowNotification("Important", "", out var important, priority: UiNotificationPriority.High), Is.True);
            Assert.That(host.TryShowNotification("Ordinary", "", out var ordinary), Is.True);
            for (int i = 0; i < 100; i++)
                Assert.That(host.TryShowNotification($"Burst {i}", "", out _), Is.True);
            Assert.That(ordinary!.IsDismissed, Is.True);
            Assert.That(important!.IsDismissed, Is.False);
            Assert.That(first!.IsDismissed, Is.False);
            Assert.That(second!.IsDismissed, Is.False);
            Assert.That(host.TryShowNotification("Low", "", out _, priority: UiNotificationPriority.Low), Is.False);
            var usage = host.GetUsage();
            Assert.That(usage.Running, Is.EqualTo(2));
            Assert.That(usage.Transient, Is.EqualTo(2));
            Assert.That(usage.Rejected, Is.EqualTo(3));
            Assert.That(usage.Evicted, Is.EqualTo(100));
            Assert.That(dispatcher.DelayedCalls, Is.EqualTo(1));
            first!.Complete("Failed", "Disk full", null, retain: true, UiNotificationOutcome.Failed);
            second!.Complete("Succeeded", "Done", retain: true);
            Assert.That(first.Priority, Is.EqualTo(UiNotificationPriority.High));
            Assert.That(first.IsDismissed, Is.False);
            Assert.That(second.IsDismissed, Is.True);
            Assert.That(host.GetUsage().Retained, Is.EqualTo(1));
            Assert.That(host.GetUsage().Running, Is.Zero);
            Assert.That(host.TryShowNotification("New operation", "", out _, running: true), Is.True);
            host.ClearNotifications();
            Assert.That(host.GetUsage().Running + host.GetUsage().Transient + host.GetUsage().Retained, Is.Zero);
            Assert.That(dispatcher.Timers, Has.All.Matches<ManualTimer>(item => !item.IsRunning && !item.HasSubscribers));
        }, new() { MaximumRunning = 2, MaximumTransient = 2, MaximumRetained = 1 });
    }

    [Test]
    public void JobAdmissionAlsoRespectsHostCapacityAndDoesNotCancelRejectedJobs()
    {
        WithHost((_, host, _) =>
        {
            host.SetReducedMotion(true);
            var running = host.ShowNotification("Manual operation", "", running: true);
            var job = new UiJobHandle<int>(new object(), []);
            var jobs = host.ObserveJobs();
            Assert.That(jobs.TryTrack(job, "Job"), Is.False);
            Assert.That(jobs.ActiveCount, Is.Zero);
            Assert.That(job.Token.IsCancellationRequested, Is.False);
            running.Complete("Done", "");
            Assert.That(jobs.TryTrack(job, "Job"), Is.True);
            Assert.That(jobs.ActiveCount, Is.EqualTo(1));
            Assert.That(jobs.RejectedTrackingAttempts, Is.EqualTo(1));
        }, new() { MaximumRunning = 1 });
    }

    [Test]
    public void ExplicitGroupUsesOneCardAndSummarizesProgressAndMixedOutcomes()
    {
        WithHost((root, host, dispatcher) =>
        {
            host.SetReducedMotion(true);
            var jobs = host.ObserveJobs(new() { MaximumActive = 1, MaximumGroupSize = 3 });
            var first = new UiJobHandle<int>(new object(), []);
            var second = new UiJobHandle<int>(new object(), []);
            var third = new UiJobHandle<int>(new object(), []);
            foreach (var job in new[] { first, second, third })
            {
                job.StartAttempt(1);
                job.Shift(UiJobStatus.Running);
            }
            first.SetProgress(.3);
            second.SetProgress(.6);
            Assert.That(jobs.TryTrackGroup(new[] { first, second, third }, "Analyze", "Batch"), Is.True);
            Assert.That(jobs.ActiveCount, Is.EqualTo(1));
            Assert.That(jobs.TrackedJobCount, Is.EqualTo(3));
            Assert.That(jobs.TryTrack(first, "Duplicate"), Is.True);
            Assert.That(jobs.TryTrackGroup(new[] { first, second }, "Duplicate group"), Is.False);
            var card = Stack(root, 90).Children.OfType<Border>().Single();
            var timer = dispatcher.Timers.Single(timer => timer.IsRepeating);
            Assert.That(Text(card), Does.Not.Contain(.3.ToString("P0")));
            third.SetProgress(.9);
            timer.Fire();
            Assert.That(Text(card), Does.Contain(.6.ToString("P0")));
            first.Complete(UiResult<int>.Success(1));
            timer.Fire();
            Assert.That(Text(card).Any(text => text.Contains("1/3", StringComparison.Ordinal)), Is.True);
            Click(card, "Cancel");
            Assert.That(first.Token.IsCancellationRequested, Is.False);
            Assert.That(second.Token.IsCancellationRequested, Is.True);
            Assert.That(third.Token.IsCancellationRequested, Is.True);
            second.Complete(UiResult<int>.Cancelled());
            third.Complete(UiResult<int>.Failure(new("test.failed", "failed")));
            timer.Fire();
            Assert.That(jobs.ActiveCount, Is.Zero);
            Assert.That(jobs.TrackedJobCount, Is.Zero);
            Assert.That(timer.IsRunning, Is.False);
            Assert.That(Text(card).Any(text => text.Contains("3/3", StringComparison.Ordinal)
                && text.Contains("1 Failed", StringComparison.Ordinal) && text.Contains("1 Cancelled", StringComparison.Ordinal)), Is.True);
            Assert.That(host.GetUsage().Retained, Is.EqualTo(1));
            Assert.That(Stack(root, 90).Children.OfType<Border>().Single(), Is.SameAs(card));
        });
    }

    [Test]
    public void GroupValidationDoesNotTrackAnyMembersOnRejection()
    {
        WithHost((_, host, _) =>
        {
            host.SetReducedMotion(true);
            var jobs = host.ObserveJobs(new() { MaximumGroupSize = 2 });
            var first = new UiJobHandle<int>(new object(), []);
            var second = new UiJobHandle<int>(new object(), []);
            var third = new UiJobHandle<int>(new object(), []);
            Assert.That(jobs.TryTrackGroup(new[] { first, second, third }, "Too large"), Is.False);
            Assert.Throws<ArgumentException>(() => jobs.TryTrackGroup(new[] { first, first }, "Duplicates"));
            Assert.That(jobs.ActiveCount, Is.Zero);
            Assert.That(jobs.TryTrack(first, "Single"), Is.True);
            Assert.That(jobs.TryTrackGroup(new[] { first, second }, "Overlap"), Is.False);
            Assert.That(jobs.TryTrack(second, "Independent"), Is.True);
            Assert.That(jobs.TrackedJobCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void ProgressDrawingIsThrottledAndHiddenSamplingResumesWithLatestState()
    {
        WithHost((root, host, dispatcher) =>
        {
            var jobs = host.ObserveJobs();
            var job = new UiJobHandle<int>(new object(), []);
            job.StartAttempt(1);
            job.Shift(UiJobStatus.Running);
            job.SetProgress(.1);
            Assert.That(jobs.TryTrack(job, "Work"), Is.True);
            var timer = dispatcher.Timers.Single(item => item.IsRepeating);
            for (int i = 0; i < 120; i++) host.AdvanceDisplayFrame(1 + i / 120d);
            Assert.That(host.GetUsage().ProgressFrames, Is.EqualTo(30));
            host.PauseDisplayFrames(true);
            Assert.That(timer.IsRunning, Is.False);
            Assert.That(dispatcher.Timers.All(item => !item.IsRunning), Is.True);
            Assert.That(host.NeedsDisplayFrames, Is.False);
            job.SetProgress(.9);
            host.AdvanceDisplayFrame(3);
            Assert.That(host.GetUsage().ProgressFrames, Is.EqualTo(30));
            host.PauseDisplayFrames(false);
            Assert.That(timer.IsRunning, Is.True);
            Assert.That(Text(Stack(root, 90)), Does.Contain(.9.ToString("P0")));
            job.Complete(UiResult<int>.Success(1));
            timer.Fire();
            FinishFrames(host, 4);
            Assert.That(timer.IsRunning, Is.False);
            Assert.That(host.NeedsDisplayFrames, Is.False);
        });
    }

    [Test]
    public void SamplingFailureDoesNotStopOtherJobsOrCancelTheFailedPresentation()
    {
        WithHost((root, host, dispatcher) =>
        {
            host.SetReducedMotion(true);
            var jobs = host.ObserveJobs(new()
            {
                StatusText = status => status == UiJobStatus.WaitingForRetry
                    ? throw new InvalidOperationException("localizer failed") : status.ToString(),
            });
            var good = new UiJobHandle<int>(new object(), []);
            var bad = new UiJobHandle<int>(new object(), []);
            good.StartAttempt(1);
            good.Shift(UiJobStatus.Running);
            bad.StartAttempt(1);
            bad.Shift(UiJobStatus.Running);
            Assert.That(jobs.TryTrack(good, "Good"), Is.True);
            Assert.That(jobs.TryTrack(bad, "Bad"), Is.True);
            good.SetProgress(.7);
            bad.Shift(UiJobStatus.WaitingForRetry);
            var timer = dispatcher.Timers.Single(item => item.IsRepeating);
            Assert.DoesNotThrow(timer.Fire);
            Assert.That(host.LastError?.Code, Is.EqualTo("notification.sample"));
            Assert.That(jobs.ActiveCount, Is.EqualTo(1));
            Assert.That(bad.Token.IsCancellationRequested, Is.False);
            Assert.That(Text(Stack(root, 90)), Does.Contain(.7.ToString("P0")));
            Assert.That(timer.IsRunning, Is.True);
            good.Complete(UiResult<int>.Success(1));
            timer.Fire();
            Assert.That(timer.IsRunning, Is.False);
        });
    }

    [Test]
    public void AccumulatedEventsReuseCardAndExpiryAndKeepDistinctKeysSeparate()
    {
        WithHost((root, host, dispatcher) =>
        {
            host.SetReducedMotion(true);
            Assert.That(host.TryAppendNotification("queue.add", "Added", "First", out var original), Is.True);
            var card = Stack(root, 90).Children.OfType<Border>().Single();
            var timer = dispatcher.Timers.Single();
            int starts = timer.StartCount;
            Assert.That(host.TryAppendNotification("queue.add", "Added", "Second", out var next), Is.True);
            Assert.That(next, Is.SameAs(original));
            Assert.That(original!.AccumulatedCount, Is.EqualTo(2));
            Assert.That(timer.StartCount, Is.EqualTo(starts + 1));
            Assert.That(dispatcher.Timers.Count, Is.EqualTo(1));
            Assert.That(Stack(root, 90).Children.OfType<Border>().Single(), Is.SameAs(card));
            Assert.That(Text(card), Does.Contain("Added (2)"));
            Assert.That(Text(card), Does.Contain("• First" + Environment.NewLine + "• Second"));
            Assert.That(host.TryAppendNotification("report.add", "Added", "Other", out var report), Is.True);
            Assert.That(report, Is.Not.SameAs(original));
            Assert.That(report!.AccumulatedCount, Is.EqualTo(1));
            Assert.That(host.GetUsage().Transient, Is.EqualTo(2));
            Assert.That(original.AccumulatedCount, Is.EqualTo(2));
            Assert.That(dispatcher.DelayedCalls, Is.EqualTo(1));
        });
    }

    [TestCase(1)]
    [TestCase(10)]
    [TestCase(1_000)]
    [TestCase(10_000)]
    public void AccumulatedPreviewBoundsItsMemoryAndCountsRepeatedEvents(int eventCount)
    {
        WithHost((root, host, dispatcher) =>
        {
            host.SetReducedMotion(true);
            UiNotification? card = null;
            for (int i = 0; i < eventCount; i++)
            {
                Assert.That(host.TryAppendNotification("queue.add", "Added", "Same track", out var current), Is.True);
                card ??= current;
                Assert.That(current, Is.SameAs(card));
            }
            Assert.That(card!.AccumulatedCount, Is.EqualTo(eventCount));
            Assert.That(host.GetUsage().Transient, Is.EqualTo(1));
            Assert.That(host.GetUsage().Evicted, Is.Zero);
            Assert.That(dispatcher.Timers.Count, Is.EqualTo(1));
            Assert.That(Text(card.Card), Does.Contain($"Added ({eventCount:N0})"));
            int visible = Math.Min(3, eventCount);
            string expected = string.Join(Environment.NewLine, Enumerable.Repeat("• Same track", visible));
            if (eventCount > visible) expected = $"… (+{eventCount - visible:N0})" + Environment.NewLine + expected;
            Assert.That(Text(card.Card), Does.Contain(expected));
            Assert.That(host.TryAppendNotification("queue.add", "Added", "New\r\nline", out _), Is.True);
            Assert.That(Text(card.Card).Any(text => text.EndsWith("• New line", StringComparison.Ordinal)), Is.True);
            Assert.That(host.TryAppendNotification("queue.add", "Added", new string('x', 2000), out _), Is.True);
            Assert.That(Text(card.Card).Any(text => text.EndsWith("• " + new string('x', 511) + "…", StringComparison.Ordinal)), Is.True);
        }, new() { MaximumAccumulatedItems = 3 });
    }

    [Test]
    public void BatchRefreshesTheSameCardOnceAndDropsTheMissingPrefixFromThePreview()
    {
        WithHost((root, host, dispatcher) =>
        {
            host.SetReducedMotion(true);
            Assert.That(host.TryAppendNotification("queue.add", "Added", "Before the batch", out var original), Is.True);
            var timer = dispatcher.Timers.Single();
            int starts = timer.StartCount;

            Assert.That(host.TryAppendNotificationBatch("queue.add", "Added", ["Earlier", "Latest"], 10_000, out var updated), Is.True);
            Assert.That(updated, Is.SameAs(original));
            Assert.That(updated!.AccumulatedCount, Is.EqualTo(10_001));
            Assert.That(host.GetUsage().Transient, Is.EqualTo(1));
            Assert.That(timer.StartCount, Is.EqualTo(starts + 1));
            Assert.That(Text(updated.Card), Does.Contain($"… (+{9_999:N0}){Environment.NewLine}• Earlier{Environment.NewLine}• Latest"));

            Assert.That(host.TryAppendNotificationBatch("queue.add", "Added", ["Next", "Last"], 2, out _), Is.True);
            var expected = $"… (+{10_000:N0}){Environment.NewLine}• Latest{Environment.NewLine}• Next{Environment.NewLine}• Last";
            Assert.That(Text(updated.Card), Does.Contain(expected));
            Assert.Throws<ArgumentException>(() => host.TryAppendNotificationBatch("queue.add", "Added", ["Valid", " "], 2, out _));
            Assert.Throws<ArgumentException>(() => host.TryAppendNotificationBatch("queue.add", "Added", ["A", "B"], 1, out _));
            Assert.That(updated.AccumulatedCount, Is.EqualTo(10_003));
            Assert.That(Text(updated.Card), Does.Contain(expected));
        }, new() { MaximumAccumulatedItems = 3 });
    }

    [Test]
    public void AccumulatedPreviewFormattingAllocatesLessThanThePreviousBuilder()
    {
        const int retained = 32, eventCount = 100, samples = 1_000;
        var accumulation = new NotificationAccumulation("preview", retained);
        string item = new('X', 256);
        accumulation.Append(Enumerable.Repeat(item, retained).ToArray(), eventCount);

        string BuildPreviousPreview()
        {
            var builder = new System.Text.StringBuilder();
            builder.Append("… (+").Append((eventCount - retained).ToString("N0")).AppendLine(")");
            for (int i = 0; i < retained; i++)
            {
                if (i != 0) builder.AppendLine();
                builder.Append("• ").Append(item);
            }
            return builder.ToString();
        }

        Assert.That(accumulation.FormatMessage(), Is.EqualTo(BuildPreviousPreview()));
        static long Allocated(Func<string> format)
        {
            GC.KeepAlive(format());
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < samples; i++) GC.KeepAlive(format());
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }

        long previous = Allocated(BuildPreviousPreview);
        long current = Allocated(accumulation.FormatMessage);
        TestContext.WriteLine($"Notification preview B/render, previous {previous / samples}, current {current / samples}");
        Assert.That(current, Is.LessThan(previous * 0.7), "The bounded preview should allocate only its output and small formatting state.");
    }

    [Test]
    public void AccumulationDoesNotReviveExpiredDismissedEvictedOrClearedCards()
    {
        WithHost((root, host, dispatcher) =>
        {
            host.SetReducedMotion(true);
            Assert.That(host.TryAppendNotification("queue.add", "Added", "First", out var expired), Is.True);
            dispatcher.Timers.Single().Fire();
            Assert.That(expired!.IsDismissed, Is.True);
            Assert.That(host.TryAppendNotification("queue.add", "Added", "Second", out var dismissed), Is.True);
            Assert.That(dismissed, Is.Not.SameAs(expired));
            Assert.That(dismissed!.AccumulatedCount, Is.EqualTo(1));
            Click(dismissed.Card, host.Style.Dismiss);
            Assert.That(dismissed.IsDismissed, Is.True);
            Assert.That(host.TryAppendNotification("queue.add", "Added", "Third", out var evicted), Is.True);
            Assert.That(host.TryShowNotification("Other", "", out _), Is.True);
            Assert.That(evicted!.IsDismissed, Is.True);
            Assert.That(host.TryAppendNotification("queue.add", "Added", "Fourth", out var cleared), Is.True);
            host.ClearNotifications();
            Assert.That(cleared!.IsDismissed, Is.True);
            Assert.That(host.TryAppendNotification("queue.add", "Added", "Fifth", out var latest), Is.True);
            Assert.That(latest, Is.Not.SameAs(cleared));
            Assert.That(latest!.AccumulatedCount, Is.EqualTo(1));
            Assert.That(host.GetUsage().Transient, Is.EqualTo(1));
        }, new() { MaximumTransient = 1 });
    }

    [Test]
    public void AccumulationHonorsPriorityCapacityAndDoesNotReviveExitingCard()
    {
        WithHost((root, host, dispatcher) =>
        {
            Assert.That(host.TryAppendNotification("queue.add", "Added", "First", out var first,
                UiNotificationPriority.High), Is.True);
            Assert.That(host.TryAppendNotification("other", "Other", "Refused", out var refused,
                UiNotificationPriority.Low), Is.False);
            Assert.That(refused, Is.Null);
            Assert.That(host.TryAppendNotification("queue.add", "New title", "Second", out var same,
                UiNotificationPriority.Low), Is.True);
            Assert.That(same, Is.SameAs(first));
            Assert.That(first!.Priority, Is.EqualTo(UiNotificationPriority.High));
            Assert.That(Text(first.Card), Does.Contain("New title (2)"));
            dispatcher.Timers.Single().Fire();
            Assert.That(first.Removing, Is.True);
            Assert.That(host.TryAppendNotification("queue.add", "Added", "Third", out var latest,
                UiNotificationPriority.High), Is.True);
            Assert.That(latest, Is.Not.SameAs(first));
            Assert.That(latest!.AccumulatedCount, Is.EqualTo(1));
            FinishFrames(host, 1);
            Assert.That(host.GetUsage().Transient, Is.EqualTo(1));
            Assert.That(Stack(root, 90).Children.OfType<Border>().Single(), Is.SameAs(latest.Card));
        }, new() { MaximumTransient = 1 });
    }

    private static void WithHost(Action<Grid, UiNotificationHost, ManualDispatcher> exercise,
        UiNotificationPolicy? policy = null, UiNotificationStyle? style = null)
    {
        var previous = DispatcherProvider.Current;
        var dispatcher = new ManualDispatcher();
        DispatcherProvider.SetCurrent(dispatcher);
        try
        {
            var root = new Grid();
            using var host = new UiNotificationHost(root, style ?? new() { SplitNotificationFlow = true, Policy = policy ?? new() }, null, () => { });
            exercise(root, host, dispatcher);
        }
        finally { DispatcherProvider.SetCurrent(previous); }
    }

    private static VerticalStackLayout Stack(Grid root, int zIndex) =>
        (VerticalStackLayout)root.Children.OfType<ScrollView>().Single(view => view.ZIndex == zIndex).Content;

    private static IEnumerable<T> Descendants<T>(IVisualTreeElement element) where T : class =>
        element.GetVisualChildren().SelectMany(child => (child is T match ? new[] { match } : []).Concat(Descendants<T>(child)));

    private static IEnumerable<string> Text(IVisualTreeElement element) => Descendants<Label>(element)
        .Where(label => label.IsVisible).Select(label => label.Text);

    private static void Click(IVisualTreeElement element, string label) =>
        ((IButton)Descendants<Button>(element).Single(button => button.Text == label)).Clicked();

    private static void FinishFrames(UiNotificationHost host, double start)
    {
        host.AdvanceDisplayFrame(start);
        host.AdvanceDisplayFrame(start + 1);
    }

    private sealed class ManualDispatcher : IDispatcherProvider, IDispatcher
    {
        internal List<ManualTimer> Timers { get; } = [];
        public IDispatcher GetForCurrentThread() => this;
        public bool IsDispatchRequired => false;
        public bool Dispatch(Action action) { action(); return true; }
        internal int DelayedCalls { get; private set; }
        public bool DispatchDelayed(TimeSpan delay, Action action) { DelayedCalls++; return true; }
        public IDispatcherTimer CreateTimer()
        {
            var timer = new ManualTimer();
            Timers.Add(timer);
            return timer;
        }
    }

    private sealed class ManualTimer : IDispatcherTimer
    {
        public TimeSpan Interval { get; set; }
        public bool IsRepeating { get; set; }
        public bool IsRunning { get; private set; }
        public event EventHandler? Tick;
        internal bool HasSubscribers => Tick is not null;
        internal int StartCount { get; private set; }
        public void Start() { IsRunning = true; StartCount++; }
        public void Stop() => IsRunning = false;
        internal void Fire()
        {
            Assert.That(IsRunning, Is.True);
            if (!IsRepeating) Stop();
            Tick?.Invoke(this, EventArgs.Empty);
        }
    }
}
