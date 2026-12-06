using Laveyana.Maui.UI.State;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Generators.Tests;

[TestFixture]
public sealed class ObservableGeneratorTests
{
    private const string StateUsing = "using Laveyana.Maui.UI.State;\n";
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp14);
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Append(typeof(IObservableState).Assembly.Location)
        .Distinct(StringComparer.Ordinal)
        .Select(static path => MetadataReference.CreateFromFile(path))
        .ToArray();

    [Test]
    public void CompilesAndEmitsAConsumerWithAnArbitraryBaseAndNullableTypes()
    {
        var input = CompilationOf("Consumer", Tree("""
            namespace Consumer;
            public class ExistingBase { public int Existing => 4; }
            [ObservableObject]
            public sealed partial class Model : ExistingBase
            {
                [Observable] public partial string Name { get; set; } = "tone";
                [Observable] public partial (string? Title, int Gain) Settings { get; set; }
                [Observable] public partial int Port { private get; set; }
                [Computed(nameof(ComputeCaption), nameof(Name), nameof(Settings))]
                public partial string? Caption { get; }
                private string? ComputeCaption() => Settings.Title ?? Name;
            }
            """, "Model.cs"));

        var output = Compile(input);
        Assert.That(output.GetTypeByMetadataName("Consumer.Model")!.AllInterfaces.Select(contract => contract.Name),
            Does.Contain(nameof(IObservableState)));
        Assert.That(Emit(output), Is.Not.Empty);
    }

    [Test]
    public void CompilesDerivedStateInAnotherAssemblyUsingTheBaseKeysAndRegistration()
    {
        var baseInput = CompilationOf("ModelBase", Tree("""
            namespace Provider;
            [ObservableObject]
            public abstract partial class Base<T> where T : class
            {
                [Observable] public partial T? Input { get; set; }
            }
            """, "Base.cs"));
        var baseReference = MetadataReference.CreateFromImage(Emit(Compile(baseInput)));
        var derivedInput = CompilationOf("ModelDerived", Tree("""
            namespace Consumer;
            [ObservableObject]
            public sealed partial class Model : Provider.Base<string>
            {
                [Computed(nameof(Compute), nameof(Input))]
                public partial int Length { get; }
                private int Compute() => Input?.Length ?? 0;
            }
            """, "Derived.cs")).AddReferences(baseReference);

        Assert.That(Emit(Compile(derivedInput)), Is.Not.Empty);
    }

    [Test]
    public void CompilesAClosedGenericEntityContractFromAnotherAssembly()
    {
        var provider = Compile(CompilationOf("EntitiesProvider", Tree("""
            namespace Provider;
            [ObservableObject, Entity]
            public partial class Base<TKey> where TKey : notnull
            {
                [EntityKey] public required TKey Id { get; init; }
            }
            """, "BaseEntity.cs")));
        var consumer = CompilationOf("EntitiesConsumer", Tree("""
            namespace Consumer;
            [ObservableObject, Entity]
            public sealed partial class Model : Provider.Base<string>;
            """, "DerivedEntity.cs")).AddReferences(MetadataReference.CreateFromImage(Emit(provider)));
        var generated = Compile(consumer);
        Assert.That(generated.GetTypeByMetadataName("Consumer.Model")!.AllInterfaces.Select(contract => contract.ToDisplayString()),
            Does.Contain("Laveyana.Maui.UI.State.Entities.IUiEntity<string>"));
        Assert.That(Emit(generated), Is.Not.Empty);
    }

    [TestCase("[ObservableObject] public class M { }", "LUI001")]
    [TestCase("[ObservableObject] public partial record M;", "LUI001")]
    [TestCase("public partial class M { [Observable] public partial int Value { get; set; } }", "LUI002")]
    [TestCase("[Entity] public partial class M { }", "LUI002")]
    [TestCase("[ObservableObject] public partial class M { [Observable] public int Value { get; set; } }", "LUI003")]
    [TestCase("[ObservableObject] public partial class M { [Observable] public static partial int Value { get; set; } }", "LUI003")]
    [TestCase("[ObservableObject] public partial class M { [ObservableCollection] public int Value => 1; }", "LUI003")]
    [TestCase("[ObservableObject] public partial class M { [ObservableCollection] public partial System.Collections.Generic.List<int> Value { get; } }", "LUI003")]
    [TestCase("[ObservableObject] public partial class M { public int ObservableKeys => 1; }", "LUI004")]
    [TestCase("[ObservableObject] public partial class M : System.ComponentModel.INotifyPropertyChanged { public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged; }", "LUI005")]
    [TestCase("[ObservableObject] public partial class M { [Computed(nameof(Get), \"Missing\")] public partial int Value { get; } private int Get() => 1; }", "LUI006")]
    [TestCase("[ObservableObject] public partial class M { [Computed(nameof(Get), null!)] public partial int Value { get; } private int Get() => 1; }", "LUI006")]
    [TestCase("[ObservableObject] public partial class M { [Computed(nameof(Get))] public partial string? Value { get; } private string Get() => \"a\"; }", "LUI007")]
    [TestCase("[ObservableObject] public partial class M { [Computed(nameof(Get), nameof(Value))] public partial int Value { get; } private int Get() => 1; }", "LUI008")]
    [TestCase("[ObservableObject] public partial class M { [Computed(nameof(Get), nameof(Other))] public partial int Value { get; } [Computed(nameof(Get), nameof(Value))] public partial int Other { get; } private int Get() => 1; }", "LUI008")]
    [TestCase("[ObservableObject, Entity] public partial class M { [EntityKey] public int? Id => null; }", "LUI009")]
    [TestCase("[ObservableObject, Entity] public partial class M { [EntityKey] public int Id { get; set; } }", "LUI009")]
    [TestCase("[ObservableObject, Entity] public partial class M { [EntityKey, Transient] public int Id => 1; }", "LUI009")]
    [TestCase("[ObservableObject, Entity] public partial class M { [EntityKey] public int Id => 1; [EntityKey] public int Second => 2; }", "LUI009")]
    [TestCase("[ObservableObject, Entity] public partial class M : Laveyana.Maui.UI.State.Entities.IUiEntity<int> { [EntityKey] public int Id => 1; public int EntityKey => Id; }", "LUI009")]
    public void InvalidDeclarationsProduceLocatedGeneratorDiagnostics(string source, string diagnosticId)
    {
        var input = CompilationOf("Invalid", Tree(source, "Invalid.cs"));
        var result = Driver().RunGenerators(input).GetRunResult();

        Assert.That(result.Results.Single().Exception, Is.Null);
        Assert.That(result.Diagnostics.Any(diagnostic =>
            diagnostic.Id == diagnosticId && diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Location.IsInSource), Is.True,
            string.Join(Environment.NewLine, result.Diagnostics));
        Assert.That(result.GeneratedTrees, Is.Empty);
    }

    [Test]
    public void KeepsUnchangedModelOutputCachedAndRegeneratesOnlyTheEditedDeclaration()
    {
        const string firstSource = "[ObservableObject] public partial class First { [Observable] public partial int Value { get; set; } }";
        var first = Tree(firstSource, "First.cs");
        var second = Tree("[ObservableObject] public partial class Second { [Observable] public partial string? Label { get; set; } }", "Second.cs");
        var unrelated = Tree("internal static class Utility { public const int Limit = 1; }", "Utility.cs");
        var input = CompilationOf("Incremental", first, second, unrelated);
        var driver = Driver(trackChanges: true).RunGenerators(input);
        Assert.That(driver.GetRunResult().GeneratedTrees, Has.Length.EqualTo(2));

        var changedUtility = Tree("internal static class Utility { public const int Limit = 2; }", "Utility.cs");
        var unrelatedEdit = input.ReplaceSyntaxTree(unrelated, changedUtility);
        driver = driver.RunGenerators(unrelatedEdit);
        var afterUnrelatedEdit = OutputReasons(driver);
        Assert.That(afterUnrelatedEdit, Is.EqualTo(new[] { IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached }));

        var renamed = Tree(firstSource.Replace("int Value", "int Level", StringComparison.Ordinal), "First.cs");
        driver = driver.RunGenerators(unrelatedEdit.ReplaceSyntaxTree(first, renamed));
        Assert.That(OutputReasons(driver), Is.EquivalentTo(new[] { IncrementalStepRunReason.Modified, IncrementalStepRunReason.Cached }));
        var result = driver.GetRunResult().Results.Single().GeneratedSources;
        Assert.That(result.Single(source => source.HintName.StartsWith("First.", StringComparison.Ordinal)).SourceText.ToString(),
            Does.Contain("@Level"));
    }

    private static CSharpCompilation CompilationOf(string name, params SyntaxTree[] syntax) =>
        CSharpCompilation.Create(name, syntax, References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable));

    private static SyntaxTree Tree(string source, string path) => CSharpSyntaxTree.ParseText(StateUsing + source, ParseOptions, path: path);

    private static GeneratorDriver Driver(bool trackChanges = false) => CSharpGeneratorDriver.Create(
        [new ObservableGenerator().AsSourceGenerator()], parseOptions: ParseOptions,
        driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: trackChanges));

    private static IncrementalStepRunReason[] OutputReasons(GeneratorDriver driver) =>
        driver.GetRunResult().Results.Single().TrackedSteps["ObservableSources"]
            .SelectMany(step => step.Outputs).Select(output => output.Reason).ToArray();

    private static Compilation Compile(Compilation input)
    {
        Driver().RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        Assert.That(diagnostics, Is.Empty);
        Assert.That(output.GetDiagnostics().Where(issue => issue.Severity >= DiagnosticSeverity.Warning), Is.Empty);
        return output;
    }

    private static byte[] Emit(Compilation compilation)
    {
        using var buffer = new MemoryStream();
        var result = compilation.Emit(buffer);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        return buffer.ToArray();
    }
}
