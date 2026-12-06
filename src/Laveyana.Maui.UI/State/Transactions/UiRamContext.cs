using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State.Transactions;

/// <summary>Coordinates atomic RAM commits and snapshot reads on one owning context.</summary>
public sealed class UiRamContext(IUiDispatcher? owner = null)
{
    private readonly int _creatingThread = Environment.CurrentManagedThreadId;
    private int _readers;
    private bool _committing;
    private bool _publishing;

    /// <summary>Gets the last group revision on the owning context.</summary>
    public long Revision { get; private set; }

    /// <summary>Creates a staged transaction on the owning context.</summary>
    public UiRamTransaction BeginTransaction()
    {
        VerifyAccess();
        return new(this);
    }

    /// <summary>Captures a consistent group of committed snapshots on the owning context.</summary>
    /// <remarks>The callback reads committed state synchronously. Its resulting immutable snapshots can be passed to background work.</remarks>
    public TResult Capture<TResult>(Func<TResult> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        VerifyAccess();
        if (_committing && !_publishing) throw new InvalidOperationException("The transaction is preparing its changes.");
        _readers++;
        try { return read(); }
        finally { _readers--; }
    }

    internal void VerifyAccess()
    {
        if (owner?.IsDispatchRequired ?? Environment.CurrentManagedThreadId != _creatingThread)
            throw new InvalidOperationException("RAM transactions and snapshot captures must use the owning context.");
    }

    internal bool TryEnterCommit()
    {
        VerifyAccess();
        if (_committing || _readers != 0) return false;
        _committing = true;
        return true;
    }

    internal void BeginPublishing(long revision)
    {
        Revision = revision;
        _publishing = true;
    }

    internal void EndCommit() => (_committing, _publishing) = (false, false);
}
