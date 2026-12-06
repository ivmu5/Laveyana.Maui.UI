namespace Laveyana.Maui.UI.State.Persistence;

// Shared across saver generic arguments and store shutdowns. A provider/selector/observer
// must not synchronously or asynchronously join another save or shutdown through this path.
// Expiration prevents captured ExecutionContexts from remaining permanently guarded.
internal sealed class UiPersistenceCallbackScope : IDisposable
{
    private static readonly AsyncLocal<UiPersistenceCallbackScope?> Current = new();
    private readonly UiPersistenceCallbackScope? _previous;
    private int _active = 1;

    private UiPersistenceCallbackScope()
    {
        _previous = Current.Value;
        Current.Value = this;
    }

    internal static bool IsActive => Current.Value is { } frame && Volatile.Read(ref frame._active) != 0;
    internal static UiPersistenceCallbackScope Enter() => new();

    public void Dispose()
    {
        Volatile.Write(ref _active, 0);
        Current.Value = _previous;
    }
}
