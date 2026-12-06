using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Laveyana.Maui.UI.Generators.ObservableGenerator;

namespace Laveyana.Maui.UI.Generators;

internal sealed class ModelParser(INamedTypeSymbol type, Compilation compilation, CancellationToken cancellationToken)
{
    private static readonly SymbolDisplayFormat QualifiedType = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
    private const string NotifyPropertyChanged = "System.ComponentModel.INotifyPropertyChanged";
    private const string Publisher = StateNamespace + "IObservablePropertyChangedPublisher";
    private const string ObservableState = StateNamespace + "IObservableState";

    private readonly ImmutableArray<Diagnostic>.Builder _diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();

    internal ModelResult Parse()
    {
        var containers = new Stack<string>();
        var metadataNames = new Stack<string>();
        for (INamedTypeSymbol? part = type; part is not null; part = part.ContainingType)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (part.IsFileLocal || part.IsRecord || part.TypeKind != TypeKind.Class ||
                part.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax(cancellationToken) is not ClassDeclarationSyntax declaration ||
                    !declaration.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                Report(GeneratorDiagnostics.Model, part, part.Name);
                return Failed();
            }

            metadataNames.Push(part.MetadataName);
            if (!SymbolEqualityComparer.Default.Equals(part, type)) containers.Push(Declare(part));
            foreach (var parameter in part.TypeParameters.Where(static parameter => Reserved(parameter.Name)))
                Report(GeneratorDiagnostics.Conflict, parameter, parameter.Name, type.Name);
        }

        if (type.IsStatic)
        {
            Report(GeneratorDiagnostics.Model, type, type.Name);
            return Failed();
        }

        var generatedBase = Ancestors(type).FirstOrDefault(candidate => HasAttribute(candidate, ObservableObject));
        bool hasPublisher = Implements(type, Publisher);
        ValidateModelMembers(generatedBase, hasPublisher);

        var properties = new List<PropertyModel>();
        var declared = type.GetMembers().OfType<IPropertySymbol>().OrderBy(static property => property.Name, StringComparer.Ordinal);
        foreach (var property in declared)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parsed = ParseProperty(property);
            if (parsed is not null) properties.Add(parsed);
        }

        var entityKey = ParseEntityKey();
        if (_diagnostics.Count > 0) return Failed();
        var ordered = SortForRegistration(properties);
        if (_diagnostics.Count > 0) return Failed();

        string @namespace = type.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : type.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", string.Empty);
        string hint = (@namespace.Length == 0 ? string.Empty : @namespace + ".") + string.Join("+", metadataNames) + ".Observable.g.cs";
        return new ModelResult(new ObservableModel(hint, @namespace, Declare(type), type.ToDisplayString(QualifiedType),
            new(containers), type.IsSealed, generatedBase is not null, hasPublisher, entityKey, new(properties), new(ordered)),
            ImmutableArray<Diagnostic>.Empty);
    }

    private void ValidateModelMembers(INamedTypeSymbol? generatedBase, bool hasPublisher)
    {
        var members = type.GetMembers().Where(static member => !member.IsImplicitlyDeclared);
        foreach (var member in members)
        {
            if (Reserved(member.Name) || (member.Name == "PropertyChanged" && !hasPublisher))
                Report(GeneratorDiagnostics.Conflict, member, member.Name, type.Name);
        }

        if (generatedBase is null)
        {
            if (Implements(type, NotifyPropertyChanged) && !hasPublisher)
                Report(GeneratorDiagnostics.Publisher, type, type.Name);
            if (Implements(type, ObservableState))
                Report(GeneratorDiagnostics.Conflict, type, "IObservableState", type.Name);
        }

        for (var ancestor = type.BaseType; ancestor is not null; ancestor = ancestor.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(ancestor, generatedBase)) break;
            foreach (var member in ancestor.GetMembers())
            {
                if (compilation.IsSymbolAccessibleWithin(member, type) &&
                    (Reserved(member.Name) || (member.Name == "PropertyChanged" && !hasPublisher && generatedBase is null)))
                    Report(GeneratorDiagnostics.Conflict, type, member.Name, type.Name);
            }
        }

        if (generatedBase is not null)
        {
            // The root owns the notification channel, including across non-generated intermediate classes.
            for (var current = type; !SymbolEqualityComparer.Default.Equals(current, generatedBase); current = current.BaseType!)
            {
                if (current.Interfaces.Any(static contract => IsType(contract, NotifyPropertyChanged) || IsType(contract, Publisher) ||
                    IsType(contract, ObservableState) || Implements(contract, NotifyPropertyChanged)))
                    Report(GeneratorDiagnostics.Conflict, type, "INotifyPropertyChanged", type.Name);
                if (current.GetMembers("PropertyChanged").Length != 0)
                    Report(GeneratorDiagnostics.Conflict, type, "PropertyChanged", type.Name);
            }
        }
    }

    private PropertyModel? ParseProperty(IPropertySymbol property)
    {
        PropertyKind kind = GetKind(property);
        if (kind == PropertyKind.None) return null;
        if (property.IsStatic || property.IsIndexer || property.RefKind != RefKind.None || property.GetMethod is null ||
            property.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal) ||
            property.Type.IsRefLikeType || property.Type is ITypeParameterSymbol { AllowsRefLikeType: true } ||
            property.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Dynamic or TypeKind.Error)
        {
            Report(GeneratorDiagnostics.Property, property, property.Name,
                "must be a readable public or internal instance property with a supported value type");
            return null;
        }

        if (Ancestors(type).SelectMany(ancestor => ancestor.GetMembers(property.Name))
            .Any(member => compilation.IsSymbolAccessibleWithin(member, type)))
        {
            Report(GeneratorDiagnostics.Conflict, property, property.Name, type.Name);
            return null;
        }

        bool source = (kind & PropertyKind.Source) != 0;
        bool computed = (kind & PropertyKind.Computed) != 0;
        if (source && computed)
        {
            Report(GeneratorDiagnostics.Property, property, property.Name, "cannot declare both [Observable] and [Computed]");
            return null;
        }

        var syntax = property.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) as PropertyDeclarationSyntax;
        if ((source || computed) && (!property.IsPartialDefinition || property.PartialImplementationPart is not null ||
            property.IsVirtual || property.IsOverride || property.IsAbstract || property.IsExtern || syntax is null ||
            syntax.Modifiers.Any(SyntaxKind.NewKeyword) || syntax.Modifiers.Any(SyntaxKind.UnsafeKeyword) ||
            source != (property.SetMethod is not null) || (computed && syntax.Initializer is not null)))
        {
            string accessors = source ? "a getter and a set or init accessor" : "only a getter and no initializer";
            Report(GeneratorDiagnostics.Property, property, property.Name,
                "must be a non-virtual partial property declaration without an implementation, with " + accessors);
            return null;
        }

        if ((kind & PropertyKind.Collection) != 0 &&
            (property.Type.SpecialType == SpecialType.System_String ||
                !(IsEnumerable(property.Type) || property.Type.AllInterfaces.Any(IsEnumerable))))
            Report(GeneratorDiagnostics.Property, property, property.Name, "must have an IEnumerable<T> type for [ObservableCollection]");

        bool initializesCollection = (kind & PropertyKind.Collection) != 0 && !source && !computed &&
            property.IsPartialDefinition && property.PartialImplementationPart is null;
        if (initializesCollection && (property.SetMethod is not null || property.IsVirtual || property.IsOverride ||
            property.IsAbstract || property.IsExtern || property.NullableAnnotation != NullableAnnotation.NotAnnotated ||
            !IsOwnedCollection(property.Type)))
        {
            Report(GeneratorDiagnostics.Property, property, property.Name,
                "must be a non-nullable, get-only, non-virtual partial UiObservableCollection<T> when the generator initializes it");
            return null;
        }

        string? evaluator = null;
        EquatableArray<DependencyModel> dependencies = default;
        if (computed)
        {
            var attribute = Attribute(property, Computed)!;
            evaluator = ParseEvaluator(property, attribute);
            dependencies = new(ParseDependencies(property, attribute));
        }

        string? setter = property.SetMethod is { } accessor
            ? AccessModifier(accessor, property) + (accessor.IsInitOnly ? "init" : "set")
            : null;
        return new PropertyModel(property.Name, property.Type.ToDisplayString(QualifiedType), Access(property.DeclaredAccessibility),
            AccessModifier(property.GetMethod, property) + "get", setter, property.IsRequired, initializesCollection, kind, evaluator, dependencies);
    }

    private string? ParseEvaluator(IPropertySymbol property, AttributeData attribute)
    {
        string? name = attribute.ConstructorArguments.Length > 0 ? attribute.ConstructorArguments[0].Value as string : null;
        if (name is not null && type.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method.MethodKind == MethodKind.Ordinary && !method.IsStatic && method.Arity == 0 && method.Parameters.Length == 0 &&
            method.RefKind == RefKind.None && SymbolEqualityComparer.IncludeNullability.Equals(method.ReturnType, property.Type)))
            return name;

        Report(GeneratorDiagnostics.Evaluator, property, property.Name, name ?? "<null>");
        return null;
    }

    private IEnumerable<DependencyModel> ParseDependencies(IPropertySymbol property, AttributeData attribute)
    {
        if (attribute.ConstructorArguments.Length < 2 || attribute.ConstructorArguments[1].IsNull)
        {
            Report(GeneratorDiagnostics.Dependency, property, property.Name, "<null>");
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var argument in attribute.ConstructorArguments[1].Values)
        {
            var name = argument.Value as string;
            var dependency = name is null ? null : FindDependency(name);
            if (name is null || dependency is null || !seen.Add(name))
            {
                Report(GeneratorDiagnostics.Dependency, property, property.Name, name ?? "<null>");
                continue;
            }

            var declaring = dependency.ContainingType;
            yield return new DependencyModel(name, SymbolEqualityComparer.Default.Equals(declaring, type)
                ? null
                : declaring.ToDisplayString(QualifiedType));
        }
    }

    private IPropertySymbol? FindDependency(string name)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            var members = current.GetMembers(name).Where(member => compilation.IsSymbolAccessibleWithin(member, type)).ToArray();
            if (members.Length == 0) continue;
            if (members.Length != 1 || members[0] is not IPropertySymbol { GetMethod: { } getter } property ||
                !compilation.IsSymbolAccessibleWithin(getter, type) || !HasAttribute(current, ObservableObject)) return null;
            return (GetKind(property) & (PropertyKind.Source | PropertyKind.Computed)) != 0 ? property : null;
        }

        return null;
    }

    private EntityKeyModel? ParseEntityKey()
    {
        var declared = Keys(type).ToArray();
        if (!HasAttribute(type, Entity))
        {
            foreach (var key in declared)
                Report(GeneratorDiagnostics.EntityKey, key, key.Name, "requires [Entity] on its declaring model");
            return null;
        }

        var keys = declared.Concat(Ancestors(type).Where(candidate => HasAttribute(candidate, ObservableObject)).SelectMany(Keys)).ToArray();
        if (keys.Length != 1)
        {
            Report(GeneratorDiagnostics.EntityKey, type, type.Name, "must have exactly one [EntityKey] property");
            return null;
        }

        var keyProperty = keys[0];
        var visibleKey = new[] { type }.Concat(Ancestors(type)).SelectMany(candidate => candidate.GetMembers(keyProperty.Name))
            .FirstOrDefault(member => compilation.IsSymbolAccessibleWithin(member, type));
        if (!IsNonNullableKey(keyProperty) || (GetKind(keyProperty) & (PropertyKind.Computed | PropertyKind.Transient)) != 0 ||
            keyProperty.SetMethod is { IsInitOnly: false } || keyProperty.GetMethod is not { } getter ||
            !compilation.IsSymbolAccessibleWithin(getter, type) || !SymbolEqualityComparer.Default.Equals(visibleKey, keyProperty))
        {
            Report(GeneratorDiagnostics.EntityKey, keyProperty, keyProperty.Name,
                "must be an accessible, non-nullable key with a getter and at most an init accessor, without [Computed] or [Transient]");
            return null;
        }

        if (type.Interfaces.Any(contract => contract.OriginalDefinition.MetadataName == "IUiEntity`1" &&
            contract.ContainingNamespace.ToDisplayString() == StateNamespace + "Entities"))
        {
            Report(GeneratorDiagnostics.EntityKey, type, type.Name, "gets its IUiEntity<TKey> implementation from the entity generator");
            return null;
        }

        return new(keyProperty.Name, keyProperty.Type.ToDisplayString(QualifiedType));
    }

    private static bool IsNonNullableKey(IPropertySymbol property)
    {
        ITypeSymbol value = property.Type;
        if (value is ITypeParameterSymbol parameter)
            return property.NullableAnnotation != NullableAnnotation.Annotated &&
                (parameter.HasNotNullConstraint || parameter.HasValueTypeConstraint ||
                    parameter.HasReferenceTypeConstraint && parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.NotAnnotated);
        return (value.IsValueType && value.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T) ||
            (value.IsReferenceType && property.NullableAnnotation == NullableAnnotation.NotAnnotated);
    }

    private IEnumerable<PropertyModel> SortForRegistration(List<PropertyModel> properties)
    {
        var sources = properties.Where(static property => property.IsSource).ToList();
        var computed = properties.Where(static property => property.IsComputed).ToDictionary(static property => property.Name, StringComparer.Ordinal);
        var remaining = computed.Keys.ToDictionary(static name => name, static _ => 0, StringComparer.Ordinal);
        var dependents = computed.Keys.ToDictionary(static name => name, static _ => new List<string>(), StringComparer.Ordinal);
        foreach (var property in computed.Values)
        {
            foreach (var dependency in property.Dependencies.Items)
            {
                if (dependency.DeclaringType is not null || !computed.ContainsKey(dependency.Name)) continue;
                remaining[property.Name]++;
                dependents[dependency.Name].Add(property.Name);
            }
        }

        var ready = new Queue<string>(computed.Keys.Where(name => remaining[name] == 0));
        while (ready.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = ready.Dequeue();
            sources.Add(computed[name]);
            foreach (var dependent in dependents[name])
                if (--remaining[dependent] == 0) ready.Enqueue(dependent);
        }

        if (remaining.Values.Any(static degree => degree != 0))
            Report(GeneratorDiagnostics.Cycle, type, type.Name, string.Join(", ", remaining.Where(static entry => entry.Value != 0).Select(static entry => entry.Key)));
        return sources;
    }

    private static string Declare(INamedTypeSymbol symbol) => "partial class @" + symbol.Name +
        (symbol.Arity == 0 ? string.Empty : "<" + string.Join(", ", symbol.TypeParameters.Select(static parameter => "@" + parameter.Name)) + ">");

    private static string AccessModifier(IMethodSymbol accessor, IPropertySymbol property) =>
        accessor.DeclaredAccessibility == property.DeclaredAccessibility ? string.Empty : Access(accessor.DeclaredAccessibility) + " ";

    private static string Access(Accessibility level) => level switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.Private => "private",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => throw new ArgumentOutOfRangeException(nameof(level)),
    };

    private static bool Reserved(string name) =>
        name is "ObservableKeys" or "ObservableProperties" || name.StartsWith("__Laveyana", StringComparison.Ordinal);

    private static bool IsEnumerable(ITypeSymbol value) =>
        value.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T;

    private static bool IsOwnedCollection(ITypeSymbol value) =>
        value.OriginalDefinition.MetadataName == "UiObservableCollection`1" &&
        value.ContainingNamespace.ToDisplayString() == StateNamespace + "Collections";

    private static IEnumerable<INamedTypeSymbol> Ancestors(INamedTypeSymbol value)
    {
        for (var current = value.BaseType; current is not null; current = current.BaseType) yield return current;
    }

    private static IEnumerable<IPropertySymbol> Keys(INamedTypeSymbol value) =>
        value.GetMembers().OfType<IPropertySymbol>().Where(property => HasAttribute(property, EntityKey));

    private static bool IsType(ITypeSymbol? typeSymbol, string name) => typeSymbol?.ToDisplayString() == name;

    private static bool Implements(INamedTypeSymbol symbol, string name) => symbol.AllInterfaces.Any(contract => IsType(contract, name));

    private static PropertyKind GetKind(IPropertySymbol property)
    {
        PropertyKind kind = PropertyKind.None;
        if (HasAttribute(property, Observable)) kind |= PropertyKind.Source;
        if (HasAttribute(property, Computed)) kind |= PropertyKind.Computed;
        if (HasAttribute(property, Collection)) kind |= PropertyKind.Collection;
        if (HasAttribute(property, EntityKey)) kind |= PropertyKind.EntityKey;
        if (HasAttribute(property, Transient)) kind |= PropertyKind.Transient;
        return kind;
    }

    internal static AttributeData? Attribute(ISymbol symbol, string marker) =>
        symbol.GetAttributes().FirstOrDefault(attribute => IsType(attribute.AttributeClass, marker));

    internal static bool HasAttribute(ISymbol symbol, string marker) => Attribute(symbol, marker) is not null;

    private ModelResult Failed() => new(null, _diagnostics.ToImmutable());

    private void Report(DiagnosticDescriptor descriptor, ISymbol symbol, params object[] arguments) =>
        _diagnostics.Add(Diagnostic.Create(descriptor,
            symbol.Locations.FirstOrDefault(static location => location.IsInSource) ?? type.Locations.FirstOrDefault(), arguments));
}
