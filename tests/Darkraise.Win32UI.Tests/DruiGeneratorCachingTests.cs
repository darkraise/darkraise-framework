namespace Darkraise.Win32UI.Tests;

using System.Collections.Immutable;
using System.Text;
using Darkraise.Win32UI.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// The generator must be combined with the compilation to resolve ViewModel symbols, which means
/// its output step re-runs on every keystroke. Reading and parsing the markup therefore has to
/// live in its own pipeline step, or every markup file in the solution is re-parsed on each edit.
/// </summary>
public class DruiGeneratorCachingTests
{
    private const string ViewModelSource = """
        namespace Darkraise.Mvvm
        {
            public class DarkraiseScreen { }
        }

        namespace Demo
        {
            public class SampleViewModel : Darkraise.Mvvm.DarkraiseScreen { }
        }
        """;

    private const string Markup = """
        <View ViewModel="Demo.SampleViewModel">
            <StackPanel />
        </View>
        """;

    private sealed class InMemoryMarkup(string path, string content) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) =>
            SourceText.From(content, Encoding.UTF8);
    }

    private static CSharpCompilation CreateCompilation(string extraSource) =>
        CSharpCompilation.Create(
            "DruiCachingTest",
            [CSharpSyntaxTree.ParseText(ViewModelSource), CSharpSyntaxTree.ParseText(extraSource)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

    [Fact]
    public void EditingUnrelatedCode_DoesNotReparseTheMarkup()
    {
        var markup = new InMemoryMarkup("Sample.draml", Markup);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new DruiGenerator().AsSourceGenerator()],
            additionalTexts: [markup],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true)
        );

        driver = driver.RunGenerators(CreateCompilation("public class Unrelated { }"));

        // A keystroke in an unrelated file: same markup, new compilation.
        driver = driver.RunGenerators(CreateCompilation("public class Unrelated { public int Added; }"));

        var steps = driver.GetRunResult().Results.Single().TrackedSteps;
        var parseSteps = steps[DruiGenerator.ParseStepName];

        Assert.NotEmpty(parseSteps);

        // Every output of the markup-reading step must be served from cache, not recomputed.
        var outputs = parseSteps.SelectMany(step => step.Outputs).ToImmutableArray();
        Assert.NotEmpty(outputs);
        Assert.All(outputs, output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));
    }

    [Fact]
    public void EditingTheMarkup_RerunsTheParse()
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new DruiGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryMarkup("Sample.draml", Markup)],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true)
        );

        var compilation = CreateCompilation("public class Unrelated { }");
        driver = driver.RunGenerators(compilation);

        // Replace the markup with different content; the parse must run again.
        driver = driver
            .ReplaceAdditionalTexts([new InMemoryMarkup("Sample.draml", Markup.Replace("StackPanel", "DockPanel"))])
            .RunGenerators(compilation);

        var steps = driver.GetRunResult().Results.Single().TrackedSteps;
        var outputs = steps[DruiGenerator.ParseStepName].SelectMany(step => step.Outputs).ToImmutableArray();

        Assert.Contains(outputs, output => output.Reason != IncrementalStepRunReason.Cached);
    }
}
