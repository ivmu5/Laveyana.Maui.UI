using Laveyana.Maui.UI.Core;
using Microsoft.Maui.Dispatching;

namespace Laveyana.Maui.UI.Dispatching;

/// <summary>Uses the dispatcher of a specific MAUI window or view.</summary>
public sealed class MauiUiDispatcher : IUiDispatcher
{
    private readonly IDispatcher _dispatcher;

    /// <summary>Creates an adapter for the dispatcher of the owner being updated.</summary>
    /// <param name="dispatcher">The dispatcher from the owning window or view.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dispatcher"/> is null.</exception>
    public MauiUiDispatcher(IDispatcher dispatcher) =>
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    /// <inheritdoc/>
    public bool IsDispatchRequired => _dispatcher.IsDispatchRequired;

    /// <inheritdoc/>
    public bool TryDispatch(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _dispatcher.Dispatch(callback);
    }
}
