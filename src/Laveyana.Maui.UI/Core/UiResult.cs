using System.Diagnostics.CodeAnalysis;

namespace Laveyana.Maui.UI.Core;

/// <summary>Identifies the terminal outcome of an operation.</summary>
public enum UiResultStatus
{
    /// <summary>The operation produced a value.</summary>
    Succeeded,
    /// <summary>The operation produced an error.</summary>
    Failed,
    /// <summary>The operation was cancelled.</summary>
    Cancelled
}

/// <summary>Represents a value, a failure, or cancellation.</summary>
/// <typeparam name="T">The type of a successful value.</typeparam>
public sealed class UiResult<T>
{
    private static readonly UiResult<T> CancelledResult = new(UiResultStatus.Cancelled, default, null);
    private readonly T? _value;

    private UiResult(UiResultStatus status, T? value, UiError? error) =>
        (Status, _value, Error) = (status, value, error);

    /// <summary>Gets the operation's terminal outcome.</summary>
    public UiResultStatus Status { get; }

    /// <summary>Gets the modeled error for a failed operation.</summary>
    public UiError? Error { get; }

    /// <summary>Gets the value from a successful operation.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure or cancellation.</exception>
    public T Value => Status == UiResultStatus.Succeeded
        ? _value!
        : throw new InvalidOperationException($"A {Status} result has no value.");

    /// <summary>Creates a successful result for the specified value.</summary>
    public static UiResult<T> Success(T value) => new(UiResultStatus.Succeeded, value, null);

    /// <summary>Creates a failed result with a modeled error.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is null.</exception>
    public static UiResult<T> Failure(UiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(UiResultStatus.Failed, default, error);
    }

    /// <summary>Gets a cancelled result.</summary>
    public static UiResult<T> Cancelled() => CancelledResult;

    /// <summary>Attempts to get the value when the operation succeeded.</summary>
    public bool TryGetValue([MaybeNullWhen(false)] out T value)
    {
        value = _value!;
        return Status == UiResultStatus.Succeeded;
    }
}
