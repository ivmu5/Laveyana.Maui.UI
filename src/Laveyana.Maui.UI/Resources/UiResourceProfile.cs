using System.Collections.ObjectModel;
using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Resources;

/// <summary>Counts CPU workers and concurrent read and write operations.</summary>
/// <param name="Cpu">The CPU worker count.</param>
/// <param name="Reads">The concurrent read count.</param>
/// <param name="Writes">The concurrent write count.</param>
public readonly record struct UiResourceAmounts(int Cpu, int Reads, int Writes)
{
    internal bool IsNonNegative => Cpu >= 0 && Reads >= 0 && Writes >= 0;

    internal bool Covers(UiResourceAmounts other) =>
        Cpu >= other.Cpu && Reads >= other.Reads && Writes >= other.Writes;

    internal UiResourceAmounts Plus(UiResourceAmounts other) =>
        new(Cpu + other.Cpu, Reads + other.Reads, Writes + other.Writes);

    internal UiResourceAmounts Minus(UiResourceAmounts other) =>
        new(Cpu - other.Cpu, Reads - other.Reads, Writes - other.Writes);

    internal UiResourceAmounts AvailableAfter(UiResourceAmounts used) =>
        new(Math.Max(0, Cpu - used.Cpu), Math.Max(0, Reads - used.Reads), Math.Max(0, Writes - used.Writes));

    internal UiResourceAmounts Intersect(UiResourceAmounts other) =>
        new(Math.Min(Cpu, other.Cpu), Math.Min(Reads, other.Reads), Math.Min(Writes, other.Writes));
}

/// <summary>Configures the maximum resource use in one group.</summary>
/// <param name="Key">The group's identifier.</param>
/// <param name="Limits">The group's concurrent resource limits.</param>
public sealed record UiResourceGroup(UiKey<UiResourceGroup> Key, UiResourceAmounts Limits);

/// <summary>Defines an immutable resource budget for one coordinator.</summary>
public sealed class UiResourceProfile
{
    /// <summary>Creates a budget with optional group limits and a CPU reserve for critical requests.</summary>
    /// <param name="capacity">The global concurrent resource limits. A zero limit pauses that resource.</param>
    /// <param name="reservedCpu">The CPU permits reserved for critical requests.</param>
    /// <param name="groups">Optional limits for individual groups.</param>
    /// <exception cref="UiConfigurationException">The capacity, reserve or group limits are invalid.</exception>
    public UiResourceProfile(UiResourceAmounts capacity, int reservedCpu = 0, IEnumerable<UiResourceGroup>? groups = null)
    {
        Capacity = capacity;
        ReservedCpu = reservedCpu;
        var configuredGroups = groups?.ToArray() ?? [];
        UiConfiguration.Validate(this, profile => Validate(profile, configuredGroups));
        GroupLimits = new ReadOnlyDictionary<UiKey<UiResourceGroup>, UiResourceAmounts>(
            configuredGroups.ToDictionary(static group => group.Key, static group => group.Limits));
    }

    /// <summary>Gets the global limits, including the reserved CPU permits.</summary>
    public UiResourceAmounts Capacity { get; }

    /// <summary>Gets the CPU permits reserved for critical requests.</summary>
    public int ReservedCpu { get; }

    /// <summary>Gets explicitly configured group limits. Other groups share the global limits.</summary>
    public IReadOnlyDictionary<UiKey<UiResourceGroup>, UiResourceAmounts> GroupLimits { get; }

    private static IEnumerable<UiError> Validate(UiResourceProfile profile, UiResourceGroup[] groups)
    {
        if (!profile.Capacity.IsNonNegative)
            yield return new("resource.capacity", "Global resource limits must be nonnegative.");
        if (profile.ReservedCpu < 0 || profile.ReservedCpu > profile.Capacity.Cpu)
            yield return new("resource.reserve", "The CPU reserve must be between zero and the global CPU limit.");

        var keys = new HashSet<UiKey<UiResourceGroup>>();
        foreach (var group in groups)
        {
            if (group?.Key is null)
            {
                yield return new("resource.group", "Every group must have a key.");
                continue;
            }
            if (!keys.Add(group.Key))
                yield return new("resource.group.duplicate", $"Group '{group.Key.Name}' is configured more than once.");
            if (!group.Limits.IsNonNegative)
                yield return new("resource.group.capacity", $"Group '{group.Key.Name}' has a negative resource limit.");
        }
    }
}
