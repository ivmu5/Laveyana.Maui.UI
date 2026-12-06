namespace Laveyana.Maui.UI.State;

internal sealed class ObservableSubscription(ObservableStateCore owner, Action<UiStateChangeSet> observer, int capacity)
    : IUiStateSubscription
{
    private readonly Queue<UiStateChangeSet> _pending = new();
    private ObservableStateCore? _owner = owner;
    private Action<UiStateChangeSet>? _observer = observer;
    private bool _suspended;
    private bool _invalidated;
    private bool _delivering;

    public void Suspend()
    {
        _owner?.VerifyAccess();
        _suspended = true;
    }

    public void Resume()
    {
        _owner?.VerifyAccess();
        _suspended = false;
        Drain();
    }

    public void Dispose()
    {
        if (_owner is not { } state) return;
        state.VerifyAccess();
        _owner = null;
        _observer = null;
        _pending.Clear();
        state.Remove(this);
    }

    internal void Deliver(UiStateChangeSet notification)
    {
        if (_observer is null) return;
        if (_pending.Count == capacity)
        {
            _pending.Clear();
            _invalidated = true;
        }
        if (!_invalidated) _pending.Enqueue(notification);
        Drain();
    }

    private void Drain()
    {
        if (_delivering || _suspended) return;
        List<Exception>? failures = null;
        _delivering = true;
        try
        {
            while (!_suspended && _observer is { } receiver)
            {
                UiStateChangeSet? next;
                if (_invalidated)
                {
                    _invalidated = false;
                    next = new(_owner!.CaptureSnapshot(), [], isInvalidation: true);
                }
                else if (!_pending.TryDequeue(out next)) break;

                try { receiver(next); }
                catch (Exception failure) { (failures ??= []).Add(failure); }
            }
        }
        finally { _delivering = false; }

        if (failures is not null) throw new AggregateException(failures);
    }
}
