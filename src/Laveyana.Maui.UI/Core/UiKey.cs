namespace Laveyana.Maui.UI.Core;

/// <summary>Identifies a named value within a given value type.</summary>
/// <typeparam name="TValue">The type associated with the key.</typeparam>
/// <remarks>Names use ordinal, case-sensitive equality.</remarks>
public sealed record UiKey<TValue>
{
    /// <summary>Creates a key with a nonblank name.</summary>
    /// <param name="name">The name to preserve and compare as supplied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or consists of whitespace.</exception>
    public UiKey(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Gets the name of the key.</summary>
    public string Name { get; }
}
