namespace Laveyana.Maui.UI.Core;

/// <summary>Owns the cancellation signal for a feature or other independently managed work.</summary>
public sealed class UiLifetime : IAsyncDisposable
{
    private readonly CancellationTokenSource _source = new();
    private readonly Lazy<Task> _shutdown;

    /// <summary>Creates an active lifetime with its own cancellation token.</summary>
    public UiLifetime()
    {
        Stopping = _source.Token;
        _shutdown = new(StopAsync);
    }

    /// <summary>Gets the token that signals shutdown. The token can be read after disposal.</summary>
    public CancellationToken Stopping { get; }

    /// <summary>Requests cancellation and awaits the callbacks run during shutdown.</summary>
    /// <remarks>
    /// Concurrent and subsequent callers observe the same completion, including callback failures.
    /// The owner awaits any jobs that use the token separately.
    /// </remarks>
    /// <exception cref="AggregateException">One or more cancellation callbacks failed.</exception>
    public ValueTask DisposeAsync() => new(_shutdown.Value);

    private async Task StopAsync()
    {
        try
        {
            await _source.CancelAsync().ConfigureAwait(false);
        }
        finally
        {
            _source.Dispose();
        }
    }
}
