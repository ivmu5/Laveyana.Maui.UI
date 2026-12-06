using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State.Collections;

/// <summary>Determines when a view updates its projection.</summary>
public enum UiCollectionViewMode
{
    /// <summary>Refreshes as part of source updates and relevant property notifications.</summary>
    Live,

    /// <summary>Coalesces invalidations until the supplied dispatcher runs the refresh.</summary>
    Deferred,

    /// <summary>Refreshes when the caller requests it.</summary>
    OnDemand,
}

/// <summary>Specifies which generated property keys affect a collection projection.</summary>
public sealed class UiCollectionDependencies
{
    private readonly HashSet<object> _keys = [];

    /// <summary>Includes changes to the given property in the view's invalidation rules.</summary>
    public UiCollectionDependencies On<TValue>(UiKey<TValue> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        _keys.Add(key);
        return this;
    }

    internal HashSet<object> Capture() => new(_keys);
}

/// <summary>Configures an independent read-only projection of an observable collection.</summary>
public sealed class UiCollectionViewOptions<T>
{
    /// <summary>Gets the predicate for including items. The predicate should be side-effect free.</summary>
    public Func<T, bool>? Filter { get; init; }

    /// <summary>Gets the sort comparer. Items that compare equal retain their source order.</summary>
    public IComparer<T>? Sort { get; init; }

    /// <summary>Gets the refresh policy.</summary>
    public UiCollectionViewMode Mode { get; init; }

    /// <summary>Gets the owning dispatcher used to schedule deferred refreshes.</summary>
    public IUiDispatcher? DeferredDispatcher { get; init; }

    /// <summary>Gets the generated keys that can invalidate the filter or sort.</summary>
    public UiCollectionDependencies? Dependencies { get; init; }

    /// <summary>Gets the supported shape of standard .NET collection events.</summary>
    public UiCollectionNotificationMode Notifications { get; init; }

    /// <summary>Gets the maximum number of entry changes retained in a detail batch.</summary>
    public int DetailLimit { get; init; } = 128;
}
