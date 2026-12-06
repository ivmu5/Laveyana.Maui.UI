namespace Laveyana.Maui.UI.State;

/// <summary>Convenience operations for concrete generated models with explicit state interface implementations.</summary>
public static class UiObservableStateExtensions
{
    /// <summary>Gets the model's committed revision, initializing state on its owner if needed.</summary>
    public static long GetRevision(this IObservableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Revision;
    }

    /// <summary>Gets the model's committed snapshot without a manual interface cast.</summary>
    public static UiStateSnapshot CaptureSnapshot(this IObservableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.CaptureSnapshot();
    }

    /// <summary>Starts a batch on the model's owning context.</summary>
    public static IDisposable BeginUpdate(this IObservableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.BeginUpdate();
    }

    /// <summary>Subscribes on the model owner; retain the returned handle until disposal.</summary>
    public static IUiStateSubscription Subscribe(this IObservableState state, Action<UiStateChangeSet> observer, int pendingCapacity = 32)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Subscribe(observer, pendingCapacity);
    }
}
