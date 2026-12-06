# Observable source generator diagnostics

English | [Русский](../../ru/maintainers/generator-diagnostics.md) · [Documentation](../README.md)

The analyzer ships with `Laveyana.Maui.UI`. It checks observable model declarations at compilation. These errors have category `ObservableState` and identify a declaration or dependency to fix in the consumer project.

| Diagnostic | Cause | What to check |
| --- | --- | --- |
| `LUI001` | Invalid observable model | The model is a non-static partial class. Its containing classes are partial, and its declaration is accessible outside the file. |
| `LUI002` | Observable marker outside an observable model | Add `[ObservableObject]` to the declaring model or remove the misplaced marker. |
| `LUI003` | Invalid observable property | Check the property type and accessors against the diagnostic. Generated source and computed properties require supported partial declarations. |
| `LUI004` | Generated member name conflict | Rename the user member that conflicts with a generated member or change the model hierarchy. |
| `LUI005` | Existing property change event | Implement `IObservablePropertyChangedPublisher` if the model supplies its own `PropertyChanged` event. |
| `LUI006` | Invalid computed dependency | Use distinct names of accessible observable dependencies, for example through `nameof`. |
| `LUI007` | Invalid computed evaluator | Use a parameterless instance method declared on the model. Its return type and nullability must match the property. |
| `LUI008` | Computed dependency cycle | Break the cycle in computed dependencies or in the properties they depend on. |
| `LUI009` | Invalid entity key | For `[Entity]`, declare exactly one supported, readable, non-nullable `[EntityKey]` with a stable value. |

The generator project maintains structured Roslyn release records as build inputs. [Diagnostic definitions](../../../src/Laveyana.Maui.UI.Generators/GeneratorDiagnostics.cs) · [Unshipped diagnostics](../../../src/Laveyana.Maui.UI.Generators/AnalyzerReleases.Unshipped.md) · [Shipped diagnostics](../../../src/Laveyana.Maui.UI.Generators/AnalyzerReleases.Shipped.md)
