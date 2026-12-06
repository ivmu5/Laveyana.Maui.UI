using Microsoft.CodeAnalysis;

namespace Laveyana.Maui.UI.Generators;

internal static class GeneratorDiagnostics
{
    internal static readonly DiagnosticDescriptor Model = Error("LUI001", "Invalid observable model",
        "'{0}' must be a non-static partial class within partial classes, with no file-local declarations");
    internal static readonly DiagnosticDescriptor Misplaced = Error("LUI002", "Observable marker outside an observable model",
        "'{0}' requires [ObservableObject] on '{1}'");
    internal static readonly DiagnosticDescriptor Property = Error("LUI003", "Invalid observable property",
        "'{0}' {1}");
    internal static readonly DiagnosticDescriptor Conflict = Error("LUI004", "Generated member name conflict",
        "Member '{0}' conflicts with generated observable state in '{1}'");
    internal static readonly DiagnosticDescriptor Publisher = Error("LUI005", "Property change publisher required",
        "'{0}' must implement IObservablePropertyChangedPublisher to use its existing PropertyChanged event");
    internal static readonly DiagnosticDescriptor Dependency = Error("LUI006", "Invalid computed dependency",
        "Computed property '{0}' must refer to a distinct, accessible observable dependency; '{1}' is invalid");
    internal static readonly DiagnosticDescriptor Evaluator = Error("LUI007", "Invalid computed evaluator",
        "Computed property '{0}' must name a parameterless instance method declared on the model with the same return type and nullability; '{1}' does not match");
    internal static readonly DiagnosticDescriptor Cycle = Error("LUI008", "Computed dependency cycle",
        "Computed properties in '{0}' contain or depend on a cycle: {1}");
    internal static readonly DiagnosticDescriptor EntityKey = Error("LUI009", "Invalid entity key",
        "'{0}' {1}");

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, "ObservableState", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
