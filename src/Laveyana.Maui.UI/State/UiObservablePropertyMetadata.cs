namespace Laveyana.Maui.UI.State;

/// <summary>Describes the roles of a generated observable model property.</summary>
[Flags]
public enum UiObservablePropertyKind
{
    /// <summary>A tracked source property.</summary>
    Source = 1,

    /// <summary>A tracked property derived from other observable properties.</summary>
    Computed = 2,

    /// <summary>A declared collection property.</summary>
    Collection = 4,

    /// <summary>The stable identifier of an entity.</summary>
    EntityKey = 8,

    /// <summary>A property excluded from persistence.</summary>
    Transient = 16,
}

/// <summary>Describes a property in a generated model without inspecting runtime members.</summary>
public sealed class UiObservablePropertyMetadata
{
    internal UiObservablePropertyMetadata(string name, Type valueType, object key, UiObservablePropertyKind kind, object[] dependencies) =>
        (Name, ValueType, Key, Kind, Dependencies) = (name, valueType, key, kind, Array.AsReadOnly(dependencies));

    /// <summary>Gets the property's CLR name.</summary>
    public string Name { get; }

    /// <summary>Gets the CLR type of the property value.</summary>
    public Type ValueType { get; }

    /// <summary>Gets the generated typed property key.</summary>
    public object Key { get; }

    /// <summary>Gets the roles declared for the property.</summary>
    public UiObservablePropertyKind Kind { get; }

    /// <summary>Gets the generated typed keys of the property's computed dependencies.</summary>
    public IReadOnlyList<object> Dependencies { get; }
}
