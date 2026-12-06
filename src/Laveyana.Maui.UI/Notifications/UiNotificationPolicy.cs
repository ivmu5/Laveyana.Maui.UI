namespace Laveyana.Maui.UI.Notifications;

/// <summary>Determines which completed cards survive capacity pressure, not job execution priority.</summary>
public enum UiNotificationPriority
{
    /// <summary>Background information.</summary>
    Low,
    /// <summary>Ordinary notification.</summary>
    Normal,
    /// <summary>Important result or warning.</summary>
    High,
    /// <summary>Highest retention preference.</summary>
    Critical,
}

/// <summary>Bounds the number of live cards and the rate of progress drawing per host.</summary>
public sealed class UiNotificationPolicy
{
    /// <summary>Maximum running cards. Existing running cards are never evicted by admission.</summary>
    public int MaximumRunning { get; init; } = 32;
    /// <summary>Maximum ordinary completed cards.</summary>
    public int MaximumTransient { get; init; } = 4;
    /// <summary>Maximum recent item lines kept per accumulating transient card. Older events remain included in its total.</summary>
    public int MaximumAccumulatedItems { get; init; } = 8;
    /// <summary>Maximum retained results in split flow.</summary>
    public int MaximumRetained { get; init; } = 8;
    /// <summary>Maximum retained results without a separate operation rail.</summary>
    public int MaximumRetainedWithoutRail { get; init; } = 3;
    /// <summary>Maximum progress drawing cadence. Card transitions retain their display-clock cadence.</summary>
    public int ProgressFramesPerSecond { get; init; } = 30;

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumRunning);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumTransient);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumAccumulatedItems, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaximumAccumulatedItems, 128);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumRetained);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumRetainedWithoutRail);
        ArgumentOutOfRangeException.ThrowIfLessThan(ProgressFramesPerSecond, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ProgressFramesPerSecond, 120);
    }
}

/// <summary>Host-owned card counts and cumulative admission/retention diagnostics. Read on the owner.</summary>
/// <param name="Running">Active operation cards.</param>
/// <param name="Transient">Non-retained completed cards.</param>
/// <param name="Retained">Retained completed cards.</param>
/// <param name="Rejected">Admission attempts refused by policy.</param>
/// <param name="Evicted">Cards removed by retention policy.</param>
/// <param name="ProgressFrames">Progress drawing passes, not individual card invalidations.</param>
public readonly record struct UiNotificationUsage(int Running, int Transient, int Retained,
    long Rejected, long Evicted, long ProgressFrames);
