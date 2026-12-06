namespace Laveyana.Maui.UI.State.Entities;

/// <summary>Keeps a canonical instance strongly retained by its store until the lease is released.</summary>
public sealed class EntityLease<TEntity> : IDisposable where TEntity : class
{
    private TEntity? _entity;
    private Action? _release;

    internal EntityLease(TEntity entity, Action release) => (_entity, _release) = (entity, release);

    /// <summary>Gets the leased instance while the lease is active.</summary>
    /// <exception cref="ObjectDisposedException">The lease has been released.</exception>
    public TEntity Entity => Volatile.Read(ref _entity) ?? throw new ObjectDisposedException(nameof(EntityLease<TEntity>));

    /// <summary>Releases the lease. Repeated calls have no effect.</summary>
    public void Dispose()
    {
        var release = Interlocked.Exchange(ref _release, null);
        if (release is null) return;
        Interlocked.Exchange(ref _entity, null);
        release();
    }
}
