namespace Laveyana.Maui.UI.Resources;

/// <summary>Owns one grant until the caller releases it.</summary>
public sealed class UiResourceLease : IDisposable
{
    private UiResourceCoordinator? _owner;
    private readonly UiResourceRequest _request;

    internal UiResourceLease(UiResourceCoordinator owner, UiResourceRequest request, UiResourceAmounts granted) =>
        (_owner, _request, Granted) = (owner, request, granted);

    /// <summary>Gets the resources granted to the caller.</summary>
    public UiResourceAmounts Granted { get; }

    internal bool NeedsRebalance(UiResourcePriority priority) =>
        Volatile.Read(ref _owner)?.NeedsRebalance(_request, Granted, priority) ?? false;

    /// <summary>Releases the entire grant exactly once.</summary>
    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release(_request, Granted);
}
