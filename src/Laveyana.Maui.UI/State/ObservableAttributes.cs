namespace Laveyana.Maui.UI.State;

/// <summary>Generates an observable state implementation for a partial class.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ObservableObjectAttribute : Attribute;

/// <summary>Generates the backing store and notifications for a partial source property.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class ObservableAttribute : Attribute;

/// <summary>Generates a cached, read-only partial property that depends on other observable properties.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class ComputedAttribute : Attribute
{
    /// <summary>Declares the evaluator and the observable properties it reads.</summary>
    /// <param name="evaluator">The name of a parameterless instance method declared on the model.</param>
    /// <param name="dependencies">The names of source and computed properties used by the evaluator.</param>
    public ComputedAttribute(string evaluator, params string[] dependencies) =>
        (Evaluator, Dependencies) = (evaluator, dependencies);

    /// <summary>Gets the name of the instance method that evaluates the property.</summary>
    public string Evaluator { get; }

    /// <summary>Gets the names of the source and computed properties read by the evaluator.</summary>
    public IReadOnlyList<string> Dependencies { get; }
}

/// <summary>Describes a collection in generated metadata and can initialize a get-only partial observable collection.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class ObservableCollectionAttribute : Attribute;

/// <summary>Generates the entity key contract for an observable model with one stable key.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EntityAttribute : Attribute;

/// <summary>Identifies the stable, non-nullable key of an observable entity.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class EntityKeyAttribute : Attribute;

/// <summary>Identifies a property that persistence consumers should exclude.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class TransientAttribute : Attribute;
