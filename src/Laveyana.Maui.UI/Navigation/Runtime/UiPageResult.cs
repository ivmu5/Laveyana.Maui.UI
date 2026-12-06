using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Navigation;

internal interface IUiPageResult
{
    Guid EntryId { get; }
    void Cancel();
}

/// <summary>Represents one result session owned by a navigation entry.</summary>
public sealed class UiPageResult<TResult> : IUiPageResult
{
    private readonly UiNavigationScope _owner;
    private readonly TaskCompletionSource<UiResult<TResult>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal UiPageResult(UiNavigationScope owner) => _owner = owner;

    internal Guid EntryId { get; } = Guid.NewGuid();

    Guid IUiPageResult.EntryId => EntryId;

    /// <summary>Gets the result, cancellation, or error of this session.</summary>
    public Task<UiResult<TResult>> Completion => _completion.Task;

    /// <summary>Completes the session after its destination has closed successfully.</summary>
    public Task<UiNavigationOutcome> CompleteAsync(TResult value, CancellationToken cancellationToken = default) =>
        _owner.CloseResultAsync(this, () => _completion.TrySetResult(UiResult<TResult>.Success(value)), cancellationToken);

    /// <summary>Dismisses the session and cancels its result after the transition commits.</summary>
    public Task<UiNavigationOutcome> CancelAsync(CancellationToken cancellationToken = default) =>
        _owner.CloseResultAsync(this, Cancel, cancellationToken);

    internal void Fail(UiError error) => _completion.TrySetResult(UiResult<TResult>.Failure(error));

    internal void Cancel() => _completion.TrySetResult(UiResult<TResult>.Cancelled());

    void IUiPageResult.Cancel() => Cancel();
}
