namespace Laveyana.Maui.UI.Navigation;

/// <summary>Identifies a page family independently of any window or view.</summary>
public abstract class UiPageKey
{
    internal UiPageKey(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Gets the page key's diagnostic name.</summary>
    public string Name { get; }

    internal abstract bool Matches(object? first, object? second);
    internal abstract int ParameterHash(object? parameters);
}

/// <summary>Identifies a page family with typed, immutable identity parameters.</summary>
public sealed class UiPageKey<TParameters> : UiPageKey
{
    private readonly IEqualityComparer<TParameters> _comparer;

    /// <summary>Creates a key with optional parameter equality.</summary>
    public UiPageKey(string name, IEqualityComparer<TParameters>? comparer = null) : base(name) =>
        _comparer = comparer ?? EqualityComparer<TParameters>.Default;

    /// <summary>Creates the address for the given identity parameters.</summary>
    public UiPageAddress At(TParameters parameters) => new(this, parameters);

    internal override bool Matches(object? first, object? second) => _comparer.Equals((TParameters)first!, (TParameters)second!);
    internal override int ParameterHash(object? parameters) => _comparer.GetHashCode((TParameters)parameters!);
}

/// <summary>Identifies a page by its declared key and parameter value.</summary>
public sealed class UiPageAddress : IEquatable<UiPageAddress>
{
    private readonly object? _parameters;

    internal UiPageAddress(UiPageKey key, object? parameters) => (Key, _parameters) = (key, parameters);

    /// <summary>Gets the page family.</summary>
    public UiPageKey Key { get; }

    /// <summary>Reads the parameters using their declaring key.</summary>
    public TParameters Get<TParameters>(UiPageKey<TParameters> key)
    {
        if (!ReferenceEquals(Key, key)) throw new ArgumentException("The key does not identify this page address.", nameof(key));
        return (TParameters)_parameters!;
    }

    /// <inheritdoc />
    public bool Equals(UiPageAddress? other) => other is not null && ReferenceEquals(Key, other.Key) && Key.Matches(_parameters, other._parameters);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is UiPageAddress address && Equals(address);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Key.ParameterHash(_parameters));
}
