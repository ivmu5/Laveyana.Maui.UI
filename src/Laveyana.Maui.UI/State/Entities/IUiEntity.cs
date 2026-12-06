namespace Laveyana.Maui.UI.State.Entities;

/// <summary>Exposes the stable key of an entity.</summary>
/// <typeparam name="TKey">The non-nullable type of the key.</typeparam>
public interface IUiEntity<out TKey> where TKey : notnull
{
    /// <summary>Gets the key assigned to the entity for its lifetime.</summary>
    TKey EntityKey { get; }
}
