using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using System.Text;

namespace Laveyana.Maui.UI.Generators;

/// <summary>Implements V1 observable state declarations at compile time.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class ObservableGenerator : IIncrementalGenerator
{
    internal const string StateNamespace = "Laveyana.Maui.UI.State.";
    internal const string ObservableObject = StateNamespace + "ObservableObjectAttribute";
    internal const string Observable = StateNamespace + "ObservableAttribute";
    internal const string Computed = StateNamespace + "ComputedAttribute";
    internal const string Collection = StateNamespace + "ObservableCollectionAttribute";
    internal const string Entity = StateNamespace + "EntityAttribute";
    internal const string EntityKey = StateNamespace + "EntityKeyAttribute";
    internal const string Transient = StateNamespace + "TransientAttribute";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var declarations = context.SyntaxProvider.ForAttributeWithMetadataName(ObservableObject, IsCandidate, ParseModel)
            .Where(static result => result is not null)
            .Select(static (result, _) => result!)
            .WithTrackingName("ObservableDeclarations");

        context.RegisterSourceOutput(declarations.Where(static result => result.Model is null),
            static (output, result) =>
            {
                foreach (var diagnostic in result.Diagnostics) output.ReportDiagnostic(diagnostic);
            });

        var sources = declarations.Where(static result => result.Model is not null)
            .Select(static (result, _) => ObservableEmitter.Emit(result.Model!))
            .WithTrackingName("ObservableSources");
        context.RegisterSourceOutput(sources,
            static (output, source) => output.AddSource(source.HintName, SourceText.From(source.Content, Encoding.UTF8)));

        foreach (var marker in new[] { Observable, Computed, Collection, Entity, EntityKey, Transient })
        {
            var misplaced = context.SyntaxProvider.ForAttributeWithMetadataName(marker, IsCandidate, FindMisplacedMarker)
                .Where(static diagnostic => diagnostic is not null);
            context.RegisterSourceOutput(misplaced, static (output, diagnostic) => output.ReportDiagnostic(diagnostic!));
        }
    }

    private static bool IsCandidate(SyntaxNode node, CancellationToken cancellationToken) => true;

    private static ModelResult? ParseModel(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        if (context.TargetSymbol is not INamedTypeSymbol type) return null;
        // An invalid duplicate attribute can appear on two partial declarations. Generate once for the symbol.
        var firstAttribute = ModelParser.Attribute(type, ObservableObject)?.ApplicationSyntaxReference;
        if (firstAttribute is null || context.TargetNode.SyntaxTree != firstAttribute.SyntaxTree ||
            !context.TargetNode.Span.Contains(firstAttribute.Span)) return null;
        return new ModelParser(type, context.SemanticModel.Compilation, cancellationToken).Parse();
    }

    private static Diagnostic? FindMisplacedMarker(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        var owner = context.TargetSymbol as INamedTypeSymbol ?? context.TargetSymbol.ContainingType;
        if (owner is null || ModelParser.HasAttribute(owner, ObservableObject)) return null;
        var marker = context.Attributes[0];
        return Diagnostic.Create(GeneratorDiagnostics.Misplaced,
            marker.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation() ?? context.TargetNode.GetLocation(),
            marker.AttributeClass!.Name, owner.Name);
    }
}
