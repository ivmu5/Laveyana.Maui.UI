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

    private static void WithHost(Action<Grid, UiNotificationHost, ManualDispatcher> exercise)
    {
        var previous = DispatcherProvider.Current;
        var dispatcher = new ManualDispatcher();
        DispatcherProvider.SetCurrent(dispatcher);
        try
        {
            var root = new Grid();
            using var host = new UiNotificationHost(root, new() { SplitNotificationFlow = true }, null, () => { });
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
        public bool DispatchDelayed(TimeSpan delay, Action action) => true;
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
        public void Start() => IsRunning = true;
        public void Stop() => IsRunning = false;
        internal void Fire()
        {
            Assert.That(IsRunning, Is.True);
            if (!IsRepeating) Stop();
            Tick?.Invoke(this, EventArgs.Empty);
        }
    }
}
