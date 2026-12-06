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
    private IDispatcherTimer? _timer;
    private bool _suspended, _disposed;

    /// <summary>Gets the current count of actively tracked job cards. Read on the host UI thread.</summary>
    public int ActiveCount => _active.Count;

    /// <summary>Gets the count of rejected tracking attempts due to capacity, not distinct jobs. Read on the UI thread.</summary>
    public long RejectedTrackingAttempts { get; private set; }

    internal UiJobNotificationAdapter(UiNotificationHost host, UiJobNotificationOptions options, bool suspended)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaximumActive, 1);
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
        if (_active.Count >= _options.MaximumActive)
        {
            if (RejectedTrackingAttempts < long.MaxValue) RejectedTrackingAttempts++;
            return false;
        }

        _known.Add(job, Seen);
        UiNotification? card = null;
        Entry? entry = null;
        try
        {
            card = _host.ShowNotification(title, details, running: true);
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

    internal void Suspend(bool suspended)
    {
        _suspended = suspended;
        if (suspended) _timer?.Stop();
        else SampleActive();
    }

    internal void Clear()
    {
        _active.Clear();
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
        if (_disposed || _suspended || _active.Count == 0) return;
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
        if (_disposed || _suspended) return;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (i >= _active.Count) break;
            Sample(_active[i]);
        }
        if (_active.Count == 0) _timer?.Stop();
        else EnsureTimer();
    }

    private void Sample(Entry entry)
    {
        if (entry.Card.Removed)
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
