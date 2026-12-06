using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Laveyana.Maui.UI.Generators;

internal sealed record ModelResult(ObservableModel? Model, ImmutableArray<Diagnostic> Diagnostics);

internal sealed record ObservableModel(
    string HintName,
    string Namespace,
    string Declaration,
    string TypeName,
    EquatableArray<string> Containers,
    bool IsSealed,
    bool HasGeneratedBase,
    bool HasPublisher,
    EntityKeyModel? EntityKey,
    EquatableArray<PropertyModel> Properties,
    EquatableArray<PropertyModel> RegistrationOrder);

internal sealed record PropertyModel(
    string Name,
    string TypeName,
    string Accessibility,
    string Getter,
    string? Setter,
    bool IsRequired,
    bool InitializesCollection,
    PropertyKind Kind,
    string? Evaluator,
    EquatableArray<DependencyModel> Dependencies)
{
    internal bool IsSource => (Kind & PropertyKind.Source) != 0;
    internal bool IsComputed => (Kind & PropertyKind.Computed) != 0;
}

[Flags]
internal enum PropertyKind
{
    None = 0,
    Source = 1,
    Computed = 2,
    Collection = 4,
    EntityKey = 8,
    Transient = 16,
}

internal sealed record DependencyModel(string Name, string? DeclaringType);

internal sealed record EntityKeyModel(string Name, string TypeName);

internal sealed record GeneratedSource(string HintName, string Content);

// ImmutableArray compares its backing storage by reference. The incremental driver needs value equality.
internal readonly struct EquatableArray<T>(IEnumerable<T> items) : IEquatable<EquatableArray<T>>
{
    private readonly ImmutableArray<T> _items = items.ToImmutableArray();

    internal ImmutableArray<T> Items => _items.IsDefault ? ImmutableArray<T>.Empty : _items;

    public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);

    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = 17;
            foreach (var item in Items)
                hash = (hash * 31) + EqualityComparer<T>.Default.GetHashCode(item!);
            return hash;
        }
    }
}
