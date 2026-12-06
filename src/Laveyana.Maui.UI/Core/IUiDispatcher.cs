namespace Laveyana.Maui.UI.Core;

/// <summary>Schedules synchronous work on an owning UI context.</summary>
public interface IUiDispatcher
{
    /// <summary>Gets whether the caller needs to dispatch to the owning context.</summary>
    bool IsDispatchRequired { get; }

    /// <summary>Attempts to schedule a callback on the owning context.</summary>
    /// <param name="callback">The work to run on the owning context.</param>
    /// <returns>True when the dispatcher accepts the callback.</returns>
    bool TryDispatch(Action callback);
}
