using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Darkraise.Testing.Generators;
using Darkraise.Testing.Running;
using Darkraise.Tests.Testing.Census;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Darkraise.Tests.Testing.Generators;

internal sealed record GeneratorRun(
    ImmutableArray<Diagnostic> GeneratorDiagnostics,
    ImmutableArray<Diagnostic> CompilationDiagnostics,
    IReadOnlyList<(string HintName, string Text)> GeneratedSources,
    Compilation Compilation,
    Assembly? Assembly,
    List<TestCase>? Cases
)
{
    public IReadOnlyList<Diagnostic> Errors =>
        [.. GeneratorDiagnostics.Concat(CompilationDiagnostics).Where(d => d.Severity == DiagnosticSeverity.Error)];

    // Warnings and errors located in the generator's own output.
    public IReadOnlyList<Diagnostic> GeneratedProblems =>
        [
            .. CompilationDiagnostics.Where(d =>
                d.Severity >= DiagnosticSeverity.Warning
                && d.Location.SourceTree is { } tree
                && GeneratedSources.Any(source => tree.FilePath.EndsWith(source.HintName, StringComparison.Ordinal))
            ),
        ];

    // What the snippet recorded through GeneratorHarness.LogSource's Log.Add, in order.
    public IReadOnlyList<string> Log
    {
        get
        {
            Assembly assembly = Assembly ?? throw new InvalidOperationException("The compilation was not loaded.");
            object entries = assembly.GetType("Log")!.GetField("Entries")!.GetValue(null)!;
            lock (entries)
                return [.. (List<string>)entries];
        }
    }
}

internal static class GeneratorHarness
{
    private const string LogSource = """
        public static class Log
        {
            public static readonly global::System.Collections.Generic.List<string> Entries = new();

            public static void Add(string entry)
            {
                lock (Entries)
                    Entries.Add(entry);
            }
        }
        """;

    private static readonly ConcurrentDictionary<string, CSharpCompilation> Bases = new(StringComparer.Ordinal);

    public static GeneratorRun Run(OutputKind kind, params string[] sources) =>
        RunWith(new TestRegistryGenerator(), "Darkraise.Testing", kind, sources);

    public static GeneratorRun Run(OutputKind kind, params (string Path, string Text)[] files) =>
        RunWith(new TestRegistryGenerator(), "Darkraise.Testing", kind, files);

    public static GeneratorRun RunWith(
        IIncrementalGenerator generator,
        string globalUsing,
        OutputKind kind,
        params string[] sources
    ) => RunWith(generator, globalUsing, kind, [.. sources.Select((text, i) => ($"Source{i}.cs", text))]);

    public static GeneratorRun RunWith(
        IIncrementalGenerator generator,
        string globalUsing,
        OutputKind kind,
        params (string Path, string Text)[] files
    )
    {
        CSharpCompilation empty = Bases.GetOrAdd(
            globalUsing,
            name => CallSiteCensus.Compile("Darkraise.Testing.Snippet", [], [name])
        );
        CSharpParseOptions parseOptions = (CSharpParseOptions)empty.SyntaxTrees[0].Options;
        CSharpCompilation compilation = empty
            .WithOptions(empty.Options.WithOutputKind(kind))
            .AddSyntaxTrees([
                CSharpSyntaxTree.ParseText(LogSource, parseOptions, "Log.cs"),
                .. files.Select(file => CSharpSyntaxTree.ParseText(file.Text, parseOptions, file.Path)),
            ]);

        GeneratorDriver driver = CSharpGeneratorDriver
            .Create([generator.AsSourceGenerator()], parseOptions: parseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        GeneratorRunResult result = driver.GetRunResult().Results.Single();
        ImmutableArray<Diagnostic> compilationDiagnostics = output.GetDiagnostics();
        List<(string, string)> generated = [.. result.GeneratedSources.Select(s => (s.HintName, s.SourceText.ToString()))];

        if (result.Diagnostics.Concat(compilationDiagnostics).Any(d => d.Severity == DiagnosticSeverity.Error))
            return new GeneratorRun(result.Diagnostics, compilationDiagnostics, generated, output, null, null);

        using MemoryStream image = new();
        Microsoft.CodeAnalysis.Emit.EmitResult emitted = output.Emit(image);
        if (!emitted.Success)
            throw new InvalidOperationException(
                "The snippet did not emit: " + emitted.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error)
            );
        image.Position = 0;
        Assembly assembly = new AssemblyLoadContext("generator-snippet", isCollectible: true).LoadFromStream(image);
        List<TestCase>? cases = assembly.GetType("DarkraiseTestRegistry") is { } registry
            ? (List<TestCase>)registry.GetMethod("Build")!.Invoke(null, null)!
            : null;
        return new GeneratorRun(result.Diagnostics, compilationDiagnostics, generated, output, assembly, cases);
    }

    public static Task<TestRunSummary> Execute(IReadOnlyList<TestCase> cases) =>
        TestRunner.RunAsync(
            cases,
            new TestRunOptions { Workers = 1 },
            TextWriter.Null,
            TextWriter.Null,
            TimeProvider.System,
            CancellationToken.None
        );
}
