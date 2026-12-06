using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Resources;

namespace Laveyana.Maui.UI.Scheduling;

/// <summary>Owns jobs with a common resource group and shutdown lifetime.</summary>
public sealed class UiJobGroup : IAsyncDisposable
{
    private readonly UiJobScheduler _scheduler;

    internal UiJobGroup(UiJobScheduler scheduler, UiKey<UiResourceGroup> resources) =>
        (_scheduler, Resources) = (scheduler, resources);

    internal HashSet<UiJobHandle> Live { get; } = new();
    internal Task? Shutdown { get; set; }

    /// <summary>Gets the resource group charged for this group's jobs.</summary>
    public UiKey<UiResourceGroup> Resources { get; }

    /// <summary>Submits work or joins a compatible job already running under the same key.</summary>
    /// <param name="options">Resource and execution settings.</param>
    /// <param name="operation">The asynchronous job callback.</param>
    /// <param name="singleFlight">An optional identity for semantically equivalent work.</param>
    /// <param name="dependencies">Previously submitted jobs that must succeed first.</param>
    /// <exception cref="InvalidOperationException">Admission is full or the key is already associated with incompatible work.</exception>
    /// <exception cref="ObjectDisposedException">The group or scheduler is closed.</exception>
    public UiJobHandle<TResult> Submit<TResult>(UiJobOptions options, Func<UiJobContext, ValueTask<TResult>> operation,
        UiKey<TResult>? singleFlight = null, IEnumerable<UiJobHandle>? dependencies = null) =>
        _scheduler.Submit(this, options, operation, singleFlight, dependencies);

    /// <summary>Closes admission and requests cancellation without joining unfinished jobs.</summary>
    /// <remarks>May be called from a job. An external owner should subsequently await disposal.</remarks>
    public void RequestStop() => _scheduler.RequestGroupStop(this);

    /// <summary>Closes admission, cancels remaining jobs and waits for their completion.</summary>
    /// <exception cref="InvalidOperationException">Called from an unfinished job. Use <see cref="RequestStop"/>.</exception>
    public ValueTask DisposeAsync() => _scheduler.CloseGroupAsync(this);
}
