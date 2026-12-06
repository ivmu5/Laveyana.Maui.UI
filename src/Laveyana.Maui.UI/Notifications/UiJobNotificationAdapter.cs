using System.Diagnostics;
using System.Runtime.CompilerServices;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Scheduling;
using Microsoft.Maui.Dispatching;

namespace Laveyana.Maui.UI.Notifications;

/// <summary>Configures a window's job notifications and action labels.</summary>
public sealed class UiJobNotificationOptions
{
    /// <summary>Maximum number of jobs shown concurrently by the adapter.</summary>
    public int MaximumActive { get; init; } = 8;

    /// <summary>Maximum jobs in one explicitly grouped card. Each group consumes one active-card slot.</summary>
    public int MaximumGroupSize { get; init; } = 64;

    /// <summary>Time between progress samples. Must be at least 50 milliseconds.</summary>
    public TimeSpan UpdateInterval { get; init; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Optional localizer for job states.</summary>
    public Func<UiJobStatus, string>? StatusText { get; init; }

    /// <summary>Button label for requesting a pause at the next checkpoint.</summary>
    public string Pause { get; init; } = "Pause";

    /// <summary>Button label for resuming a paused job or releasing a pending pause.</summary>
    public string Resume { get; init; } = "Resume";

    /// <summary>Button label for requesting cancellation.</summary>
    public string Cancel { get; init; } = "Cancel";

    /// <summary>Status text while the cancellation request is in progress.</summary>
    public string Cancelling { get; init; } = "Cancelling";
}

/// <summary>Displays and controls jobs explicitly registered with the owning notification host.</summary>
public sealed class UiJobNotificationAdapter
{
    private static readonly object Seen = new();
    private readonly UiNotificationHost _host;
    private readonly UiJobNotificationOptions _options;
    private readonly ConditionalWeakTable<UiJobHandle, object> _known = new();
    private readonly List<Entry> _active = [];
    private readonly List<GroupEntry> _groups = [];
    private bool _sampling;
    private IDispatcherTimer? _timer;
    private bool _suspended, _disposed;

    /// <summary>Gets the count of actively tracked cards, including grouped cards. Read on the host UI thread.</summary>
    public int ActiveCount => _active.Count + _groups.Count;

    /// <summary>Gets the number of jobs represented by actively tracked cards, including groups.</summary>
    public int TrackedJobCount => _active.Count + _groups.Sum(group => group.Jobs.Length);

    /// <summary>Gets rejected admission attempts (capacity, overlap or sampling), not distinct jobs. Read on the UI thread.</summary>
    public long RejectedTrackingAttempts { get; private set; }

    internal UiJobNotificationAdapter(UiNotificationHost host, UiJobNotificationOptions options, bool suspended)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaximumActive, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaximumGroupSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MaximumGroupSize, 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.UpdateInterval, TimeSpan.FromMilliseconds(50));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.UpdateInterval, TimeSpan.FromMilliseconds(int.MaxValue));
        (_host, _options, _suspended) = (host, options, suspended);
    }

    /// <summary>Shows one card per job. Use on the notification host's UI thread.</summary>
    /// <returns>False if the active limit is reached. A previously registered job returns true.</returns>
    /// <remarks>The adapter observes the job. Clearing or closing the host releases the card.</remarks>
    public bool TryTrack<TResult>(UiJobHandle<TResult> job, string title, string details = "",
        IReadOnlyList<UiNotificationAction>? completionActions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(details);
        if (_known.TryGetValue(job, out _)) return true;
        if (!CanAdmit()) return Reject();

        _known.Add(job, Seen);
        UiNotification? card = null;
        Entry? entry = null;
        try
        {
            if (!_host.TryShowNotification(title, details, out card, running: true))
            {
                _known.Remove(job);
                return Reject();
            }
            entry = new Entry(job, card, title, details, completionActions?.ToArray(),
                () => job.WaitForCompletionAsync(default).GetAwaiter().GetResult().Error);
            _active.Add(entry);
            Sample(entry);
            EnsureTimer();
            return true;
        }
        catch
        {
            _known.Remove(job);
            if (entry is not null) _active.Remove(entry);
            if (card is not null) _host.RemoveCard(card);
            throw;
        }
    }

    // Do not sample callbacks during admission. Prune handles whose card was explicitly cleared.
    private bool CanAdmit()
    {
        if (_sampling) return false;
        _active.RemoveAll(static entry => entry.Card.IsDismissed);
        _groups.RemoveAll(static group => group.Card.IsDismissed);
        return ActiveCount < _options.MaximumActive;
    }

    private bool Reject()
    {
        if (RejectedTrackingAttempts < long.MaxValue) RejectedTrackingAttempts++;
        return false;
    }

    /// <summary>Tracks a fixed set of distinct, previously untracked jobs as a single operation card.</summary>
    /// <remarks>Each job contributes equal weight. Progress is indeterminate until every unfinished
    /// job reports progress. Group cancellation requests cancellation of all unfinished members.
    /// Individual job controls and mixed-result detail remain the application's responsibility.</remarks>
    public bool TryTrackGroup(IReadOnlyList<UiJobHandle> jobs, string title, string details = "",
        IReadOnlyList<UiNotificationAction>? completionActions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(details);
        if (jobs.Count == 0) throw new ArgumentException("A notification group must contain a job.", nameof(jobs));
        if (jobs.Count > _options.MaximumGroupSize || !CanAdmit()) return Reject();
        var members = new UiJobHandle[jobs.Count];
        var unique = new HashSet<UiJobHandle>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < members.Length; i++)
        {
            var job = jobs[i];
            ArgumentNullException.ThrowIfNull(job);
            if (!unique.Add(job)) throw new ArgumentException("A notification group cannot repeat a job.", nameof(jobs));
            if (_known.TryGetValue(job, out _)) return Reject();
            members[i] = job;
        }
        UiNotification? card = null;
        GroupEntry? group = null;
        try
        {
            if (!_host.TryShowNotification(title, details, out card, running: true)) return Reject();
            foreach (var job in members) _known.Add(job, Seen);
            group = new GroupEntry(members, card, title, details, completionActions?.ToArray());
            _groups.Add(group);
            SampleGroup(group);
            EnsureTimer();
            return true;
        }
        catch
        {
            foreach (var job in members) _known.Remove(job);
            if (group is not null) _groups.Remove(group);
            if (card is not null) _host.RemoveCard(card);
            throw;
        }
    }

    internal void Suspend(bool suspended)
    {
        _suspended = suspended;
        if (suspended) _timer?.Stop();
        else SampleActive();
    }

    internal void Clear()
    {
        _active.Clear();
        _groups.Clear();
        _known.Clear();
        _timer?.Stop();
    }

    internal void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Clear();
        if (_timer is not { } timer) return;
        timer.Tick -= OnTick;
        _timer = null;
    }

    private void EnsureTimer()
    {
        if (_disposed || _suspended || ActiveCount == 0) return;
        if (_timer is null)
        {
            _timer = _host.Dispatcher.CreateTimer();
            _timer.Interval = _options.UpdateInterval;
            _timer.IsRepeating = true;
            _timer.Tick += OnTick;
        }
        if (!_timer.IsRunning) _timer.Start();
    }

    private void OnTick(object? sender, EventArgs args) => SampleActive();

    private void SampleActive()
    {
        if (_disposed || _suspended || _sampling) return;
        _sampling = true;
        try
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (i >= _active.Count) continue;
                var entry = _active[i];
                try { Sample(entry); }
                catch (Exception failure)
                {
                    _active.Remove(entry);
                    _known.Remove(entry.Job);
                    RemoveFaultedCard(entry.Card, failure);
                }
            }
            for (int i = _groups.Count - 1; i >= 0; i--)
            {
                if (i >= _groups.Count) continue;
                var group = _groups[i];
                try { SampleGroup(group); }
                catch (Exception failure)
                {
                    _groups.Remove(group);
                    foreach (var job in group.Jobs) _known.Remove(job);
                    RemoveFaultedCard(group.Card, failure);
                }
            }
        }
        finally
        {
            _sampling = false;
            if (ActiveCount == 0) _timer?.Stop();
            else EnsureTimer();
        }
    }

    private void RemoveFaultedCard(UiNotification card, Exception failure)
    {
        try { _host.RemoveCard(card); }
        catch (Exception cleanup) { failure = new AggregateException(failure, cleanup).Flatten(); }
        _host.ReportError("notification.sample", failure);
    }

    private void SampleGroup(GroupEntry group)
    {
        if (group.Card.IsDismissed) { _groups.Remove(group); return; }
        int completed = 0, failed = 0, cancelled = 0;
        bool determinate = true, waiting = true, cancelling = false;
        double total = 0;
        foreach (var job in group.Jobs)
        {
            bool finished = job.Finished.IsCompleted;
            var snapshot = job.Snapshot;
            if (finished)
            {
                completed++;
                if (snapshot.Status == UiJobStatus.Failed) failed++;
                else if (snapshot.Status == UiJobStatus.Cancelled) cancelled++;
                total += 1;
            }
            else
            {
                if (snapshot.Progress is { } progress && double.IsFinite(progress)) total += Math.Clamp(progress, 0, 1);
                else determinate = false;
                if (snapshot.Status == UiJobStatus.Running && job.PauseTask is null) waiting = false;
                cancelling |= job.Token.IsCancellationRequested;
            }
        }
        var state = new GroupSample(completed, failed, cancelled,
            determinate ? total / group.Jobs.Length : null, waiting, cancelling);
        if (state == group.Previous) return;
        string counts = $"{completed}/{group.Jobs.Length} · {Describe(UiJobStatus.Succeeded, "")}";
        if (failed > 0) counts += $" · {failed} {Describe(UiJobStatus.Failed, "")}";
        if (cancelled > 0) counts += $" · {cancelled} {Describe(UiJobStatus.Cancelled, "")}";
        if (group.Details.Length != 0) counts = group.Details + " · " + counts;
        if (completed == group.Jobs.Length)
        {
            _groups.Remove(group);
            var outcome = failed != 0 ? UiNotificationOutcome.Failed
                : cancelled != 0 && cancelled != completed ? UiNotificationOutcome.Warning
                : cancelled != 0 ? UiNotificationOutcome.Cancelled : UiNotificationOutcome.Succeeded;
            group.Card.Complete(group.Title, counts, group.CompletionActions, retain: true, outcome);
            return;
        }
        if (group.Previous is { Progress: not null } && state.Progress is null) group.Card.ResetProgress();
        IReadOnlyList<UiNotificationAction>? actions = group.Previous is null
            ? [new(_options.Cancel, () =>
                {
                    foreach (var job in group.Jobs)
                        if (!job.Finished.IsCompleted) job.RequestCancellation();
                })] : null;
        group.Previous = state;
        group.Card.Update(cancelling ? _options.Cancelling + " · " + counts : counts, state.Progress, actions, waiting);
    }

    private readonly record struct GroupSample(int Completed, int Failed, int Cancelled, double? Progress, bool Waiting, bool Cancelling);

    private sealed class GroupEntry(UiJobHandle[] jobs, UiNotification card, string title, string details,
        IReadOnlyList<UiNotificationAction>? completionActions)
    {
        internal UiJobHandle[] Jobs { get; } = jobs;
        internal UiNotification Card { get; } = card;
        internal string Title { get; } = title;
        internal string Details { get; } = details;
        internal IReadOnlyList<UiNotificationAction>? CompletionActions { get; } = completionActions;
        internal GroupSample? Previous { get; set; }
    }

    private void Sample(Entry entry)
    {
        if (entry.Card.IsDismissed)
        {
            _active.Remove(entry);
            return;
        }
        bool finished = entry.Job.Finished.IsCompleted;
        var snapshot = entry.Job.Snapshot;
        if (finished)
        {
            _active.Remove(entry);
            var outcome = snapshot.Status switch
            {
                UiJobStatus.Failed => UiNotificationOutcome.Failed,
                UiJobStatus.Cancelled => UiNotificationOutcome.Cancelled,
                _ => UiNotificationOutcome.Succeeded,
            };
            string message = entry.Error()?.Message ?? Describe(snapshot.Status, entry.Details);
            entry.Card.Complete(entry.Title, message, entry.CompletionActions, retain: true, outcome);
            return;
        }

        bool pauseRequested = entry.Job.PauseTask is not null;
        bool cancelling = entry.Job.Token.IsCancellationRequested;
        if (snapshot == entry.Snapshot && entry.PauseRequested == pauseRequested && entry.Cancelling == cancelling) return;

        IReadOnlyList<UiNotificationAction>? actions = null;
        if (entry.Snapshot is null || entry.PauseRequested != pauseRequested || entry.Cancelling != cancelling)
        {
            actions = cancelling ? [] :
            [
                new(pauseRequested ? _options.Resume : _options.Pause,
                    pauseRequested ? () => entry.Job.Resume() : () => entry.Job.Pause()),
                new(_options.Cancel, () => _ = CancelAsync(entry.Job)),
            ];
        }
        if (snapshot.Progress is null && entry.Snapshot?.Progress is not null) entry.Card.ResetProgress();
        entry.Snapshot = snapshot;
        entry.PauseRequested = pauseRequested;
        entry.Cancelling = cancelling;
        entry.Card.Update(cancelling ? _options.Cancelling : Describe(snapshot.Status, entry.Details), snapshot.Progress,
            actions, waiting: pauseRequested || snapshot.Status != UiJobStatus.Running || cancelling);
    }

    private string Describe(UiJobStatus status, string details)
    {
        string text = _options.StatusText?.Invoke(status) ?? status switch
        {
            UiJobStatus.Queued => "Queued",
            UiJobStatus.WaitingForDependencies => "Waiting for prerequisites",
            UiJobStatus.WaitingForResources => "Waiting for resources",
            UiJobStatus.Running => "Running",
            UiJobStatus.Paused => "Paused",
            UiJobStatus.Waiting => "Waiting",
            UiJobStatus.WaitingForRetry => "Waiting to retry",
            UiJobStatus.Succeeded => "Completed",
            UiJobStatus.Failed => "Failed",
            UiJobStatus.Cancelled => "Cancelled",
            _ => status.ToString(),
        };
        return details.Length == 0 ? text : status == UiJobStatus.Running ? details : text + " · " + details;
    }

    private static async Task CancelAsync(UiJobHandle job)
    {
        try { await job.CancelAsync().ConfigureAwait(false); }
        catch (Exception failure) { Debug.WriteLine(failure); }
    }

    private sealed class Entry(UiJobHandle job, UiNotification card, string title, string details,
        IReadOnlyList<UiNotificationAction>? completionActions, Func<UiError?> error)
    {
        internal UiJobHandle Job { get; } = job;
        internal UiNotification Card { get; } = card;
        internal string Title { get; } = title;
        internal string Details { get; } = details;
        internal IReadOnlyList<UiNotificationAction>? CompletionActions { get; } = completionActions;
        internal Func<UiError?> Error { get; } = error;
        internal UiJobSnapshot? Snapshot { get; set; }
        internal bool PauseRequested { get; set; }
        internal bool Cancelling { get; set; }
    }
}
