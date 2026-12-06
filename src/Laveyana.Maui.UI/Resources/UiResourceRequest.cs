using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Resources;

/// <summary>Sets the initial priority of a resource request.</summary>
public enum UiResourcePriority
{
    /// <summary>Uses the lowest initial priority.</summary>
    Idle,
    /// <summary>Runs after normal work when requests first enter the queue.</summary>
    Low,
    /// <summary>Uses the standard initial priority.</summary>
    Normal,
    /// <summary>Starts ahead of normal requests.</summary>
    AboveNormal,
    /// <summary>Starts ahead of above-normal requests.</summary>
    High,
    /// <summary>Starts at the highest priority and can access the critical CPU reserve.</summary>
    Critical
}

/// <summary>Requests a single atomic grant of CPU, read and write permits.</summary>
/// <param name="Group">The group charged for this request.</param>
/// <param name="MinimumCpu">The number of CPU workers required to begin.</param>
/// <param name="PreferredCpu">The CPU worker target while other requests wait.</param>
/// <param name="MaximumCpu">The CPU worker limit when this request can use spare capacity.</param>
/// <param name="Reads">The number of concurrent reads required.</param>
/// <param name="Writes">The number of concurrent writes required.</param>
/// <param name="Priority">The initial priority.</param>
public sealed record UiResourceRequest(
    UiKey<UiResourceGroup> Group,
    int MinimumCpu = 0,
    int PreferredCpu = 0,
    int MaximumCpu = 0,
    int Reads = 0,
    int Writes = 0,
    UiResourcePriority Priority = UiResourcePriority.Normal)
{
    /// <summary>Whether a request that cannot fit the current profile may wait for a future profile.</summary>
    /// <remarks>True preserves intentional resource pauses. Set false to reject impossible requests.</remarks>
    public bool WaitForProfileChanges { get; init; } = true;

    internal UiResourceAmounts Minimum => new(MinimumCpu, Reads, Writes);
    internal bool IsCritical => Priority == UiResourcePriority.Critical;

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Group);
        if (!Minimum.IsNonNegative || PreferredCpu < MinimumCpu || MaximumCpu < PreferredCpu)
            throw new ArgumentException("Resource counts must be nonnegative and CPU limits must be ordered.");
        if (Minimum == default)
            throw new ArgumentException("At least one CPU, read or write permit must be required.");
        if (!Enum.IsDefined(Priority)) throw new ArgumentOutOfRangeException(nameof(Priority));
    }
}

/// <summary>The current coordinator usage and number of waiting requests.</summary>
/// <param name="InUse">Resources currently held by leases.</param>
/// <param name="Pending">The number of requests waiting for a lease.</param>
public readonly record struct UiResourceUsage(UiResourceAmounts InUse, int Pending);

// One control per job, with updates serialized by its coordinator.
internal sealed class UiResourcePriorityControl(UiResourcePriority priority)
{
    private int _priority = (int)priority;
    internal UiResourcePriority Priority => (UiResourcePriority)Volatile.Read(ref _priority);
    internal void Set(UiResourcePriority value) => Volatile.Write(ref _priority, (int)value);
}
