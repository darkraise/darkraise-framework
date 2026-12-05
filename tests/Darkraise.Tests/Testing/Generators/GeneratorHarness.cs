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

    private const string Adapter = "Darkraise.Testing.Platform";

    private static readonly ConcurrentDictionary<(string GlobalUsing, bool Platform), CSharpCompilation> Bases = new();

    public static GeneratorRun Run(OutputKind kind, params string[] sources) =>
        RunWith(new TestRegistryGenerator(), "Darkraise.Testing", kind, sources);

    // The tests' own bin holds the platform adapter, so a snippet references it only when asked to.
    public static GeneratorRun Run(OutputKind kind, bool platform, params string[] sources) =>
        Run(
            new TestRegistryGenerator(),
            "Darkraise.Testing",
            kind,
            platform,
            [.. sources.Select((text, i) => ($"Source{i}.cs", text))]
        );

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
    ) => Run(generator, globalUsing, kind, platform: false, files);

    private static GeneratorRun Run(
        IIncrementalGenerator generator,
        string globalUsing,
        OutputKind kind,
        bool platform,
        (string Path, string Text)[] files
    )
    {
        CSharpCompilation compilation = Compile(globalUsing, kind, platform, files, out CSharpParseOptions parseOptions);

        GeneratorDriver driver = CSharpGeneratorDriver
            .Create([generator.AsSourceGenerator()], parseOptions: parseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        GeneratorRunResult result = driver.GetRunResult().Results.Single();
        ImmutableArray<Diagnostic> compilationDiagnostics = output.GetDiagnostics();
        List<(string, string)> generated = [.. result.GeneratedSources.Select(s => (s.HintName, s.SourceText.ToString()))];

        // The generator's own errors do not stop the compilation, so its registry is still loaded and checked.
        if (compilationDiagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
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
        IReadOnlyList<string> dropped = Dropped(output, cases ?? [], result.Diagnostics);
        if (dropped.Count > 0)
            throw new InvalidOperationException(
                "The generator built no case and reported no diagnostic for " + string.Join(", ", dropped)
            );
        return new GeneratorRun(result.Diagnostics, compilationDiagnostics, generated, output, assembly, cases);
    }

    private static CSharpCompilation Compile(
        string globalUsing,
        OutputKind kind,
        bool platform,
        (string Path, string Text)[] files,
        out CSharpParseOptions parseOptions
    )
    {
        CSharpCompilation empty = Bases.GetOrAdd(
            (globalUsing, platform),
            key =>
            {
                CSharpCompilation all = CallSiteCensus.Compile("Darkraise.Testing.Snippet", [], [key.GlobalUsing]);
                return key.Platform
                    ? all
                    : all.RemoveReferences(
                        all.References.Where(reference => Path.GetFileNameWithoutExtension(reference.Display) == Adapter)
                    );
            }
        );
        CSharpParseOptions options = parseOptions = (CSharpParseOptions)empty.SyntaxTrees[0].Options;
        return empty
            .WithOptions(empty.Options.WithOutputKind(kind))
            .AddSyntaxTrees([
                CSharpSyntaxTree.ParseText(LogSource, options, "Log.cs"),
                .. files.Select(file => CSharpSyntaxTree.ParseText(file.Text, options, file.Path)),
            ]);
    }

    // One driver's result for `files`, then its result after each edit in turn: an edit replaces the file of its path,
    // adds it when there is none, and removes it when its text is null.
    public static IReadOnlyList<GeneratorRunResult> RunIncrementally(
        (string Path, string Text)[] files,
        params (string Path, string? Text)[] edits
    )
    {
        CSharpCompilation compilation = Compile(
            "Darkraise.Testing",
            OutputKind.DynamicallyLinkedLibrary,
            platform: false,
            files,
            out CSharpParseOptions parseOptions
        );
        GeneratorDriver driver = CSharpGeneratorDriver
            .Create([new TestRegistryGenerator().AsSourceGenerator()], parseOptions: parseOptions)
            .RunGenerators(compilation);
        List<GeneratorRunResult> results = [driver.GetRunResult().Results.Single()];
        foreach ((string path, string? text) in edits)
        {
            SyntaxTree? old = compilation.SyntaxTrees.FirstOrDefault(tree => tree.FilePath == path);
            SyntaxTree? edited = text is null ? null : CSharpSyntaxTree.ParseText(text, parseOptions, path);
            compilation = (old, edited) switch
            {
                (not null, not null) => compilation.ReplaceSyntaxTree(old, edited),
                (not null, null) => compilation.RemoveSyntaxTrees(old),
                (null, not null) => compilation.AddSyntaxTrees(edited),
                _ => throw new ArgumentException("There is no file " + path + " to remove.", nameof(edits)),
            };
            driver = driver.RunGenerators(compilation);
            results.Add(driver.GetRunResult().Results.Single());
        }
        return results;
    }

    // Every test method of a concrete class (inherited ones per class) with no case and no DRTEST diagnostic located
    // inside the method's declaration, its declaring class's or the concrete class's.
    public static IReadOnlyList<string> Dropped(
        Compilation compilation,
        IReadOnlyList<TestCase> cases,
        IReadOnlyList<Diagnostic> diagnostics
    )
    {
        if (compilation.GetTypeByMetadataName("Darkraise.Testing.FactAttribute") is not { } fact)
            return [];
        Diagnostic[] reported = [.. diagnostics.Where(d => d.Id.StartsWith("DRTEST", StringComparison.Ordinal))];
        List<string> dropped = [];
        foreach (INamedTypeSymbol type in Classes(compilation.Assembly.GlobalNamespace))
        {
            if (type.IsAbstract)
                continue;
            string className = FullName(type);
            for (INamedTypeSymbol? declaring = type; declaring is not null; declaring = declaring.BaseType)
            {
                foreach (IMethodSymbol method in declaring.GetMembers().OfType<IMethodSymbol>())
                {
                    if (!method.GetAttributes().Any(attribute => DerivesFrom(attribute.AttributeClass, fact)))
                        continue;
                    string id = className + "." + method.Name;
                    if (cases.Any(c => c.Id == id || c.Id.StartsWith(id + "[", StringComparison.Ordinal)))
                        continue;
                    if (reported.Any(d => Inside(d, method) || Inside(d, declaring) || Inside(d, type)))
                        continue;
                    dropped.Add(id);
                }
            }
        }
        return dropped;
    }

    private static IEnumerable<INamedTypeSymbol> Classes(INamespaceOrTypeSymbol container)
    {
        foreach (ISymbol member in container.GetMembers())
        {
            if (member is INamespaceSymbol ns)
            {
                foreach (INamedTypeSymbol type in Classes(ns))
                    yield return type;
            }
            else if (member is INamedTypeSymbol { TypeKind: TypeKind.Class } type)
            {
                yield return type;
                foreach (INamedTypeSymbol nested in Classes(type))
                    yield return nested;
            }
        }
    }

    private static bool Inside(Diagnostic diagnostic, ISymbol symbol)
    {
        string path = diagnostic.Location.GetLineSpan().Path;
        return symbol.DeclaringSyntaxReferences.Any(reference =>
            reference.SyntaxTree.FilePath == path && reference.Span.Contains(diagnostic.Location.SourceSpan)
        );
    }

    private static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol baseType)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
                return true;
        }
        return false;
    }

    private static string FullName(INamedTypeSymbol type)
    {
        string name = type.Name;
        for (INamedTypeSymbol? outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
            name = outer.Name + "." + name;
        return type.ContainingNamespace.IsGlobalNamespace ? name : type.ContainingNamespace.ToDisplayString() + "." + name;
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
