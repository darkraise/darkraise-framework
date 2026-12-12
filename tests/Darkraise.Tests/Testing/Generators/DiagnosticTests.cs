using Darkraise.Testing.Generators;
using Darkraise.Testing.Running;
using Darkraise.Tests.Testing.Census;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Darkraise.Tests.Testing.Generators;

public sealed class DiagnosticTests
{
    private const string Healthy = """

        public class Ok
        {
            [Fact]
            public void Fine() { }
        }
        """;

    // Id, the snippet's class C, a unique text around the located declaration, the located text, the method that
    // must build no case.
    public static TheoryData<string, string, string, string, string> Shapes =>
        new()
        {
            { "DRTEST001", "public class C { [Fact] public void Bad<T>() { } }", "Bad<T>", "Bad", "N.C.Bad" },
            { "DRTEST002", "public class C<T> { [Fact] public void M() { } }", "class C<T>", "C", "N.C.M" },
            {
                "DRTEST003",
                "public class C { [Theory] [InlineData(1)] public void Bad(params int[] values) { } }",
                "values)",
                "values",
                "N.C.Bad"
            },
            {
                "DRTEST004",
                "public class C { [Fact] public async void Bad() => await Task.Yield(); }",
                "Bad()",
                "Bad",
                "N.C.Bad"
            },
            { "DRTEST005", "public class C { [Fact] private void Bad() { } }", "Bad()", "Bad", "N.C.Bad" },
            { "DRTEST005", "public class C { [Fact] protected void Bad() { } }", "Bad()", "Bad", "N.C.Bad" },
            {
                "DRTEST005",
                "public class C { private class Hidden { [Fact] public void M() { } } }",
                "Hidden {",
                "Hidden",
                "N.C.Hidden.M"
            },
            { "DRTEST006", "public class C { public C(int value) { } [Fact] public void M() { } }", "C(int", "C", "N.C.M" },
            {
                "DRTEST006",
                "public class C { public C() { } public C(ITestOutputHelper output) { } [Fact] public void M() { } }",
                "class C",
                "C",
                "N.C.M"
            },
            {
                "DRTEST007",
                "public class C { [Theory] [InlineData(1)] public void M(int x) { } [Theory] [InlineData(\"a\")] public void M(string s) { } }",
                "M(string",
                "M",
                "N.C.M"
            },
            { "DRTEST008", "public class C { [Theory] public void Bad(int x) { } }", "Bad(", "Bad", "N.C.Bad" },
            {
                "DRTEST009",
                "public class C { [Theory] [InlineData(1)] public void Bad(int x, int y) { } }",
                "InlineData(1)",
                "InlineData(1)",
                "N.C.Bad"
            },
            {
                "DRTEST009",
                "public class C { [Theory] [InlineData(1, 2, 3)] public void Bad(int x, int y) { } }",
                "InlineData(1, 2, 3)",
                "InlineData(1, 2, 3)",
                "N.C.Bad"
            },
            {
                "DRTEST009",
                "public class C { [Theory] [InlineData(\"a\")] public void Bad(int x) { } }",
                "InlineData(\"a\")",
                "InlineData(\"a\")",
                "N.C.Bad"
            },
            {
                "DRTEST010",
                "public class C { [Theory] [MemberData(\"Missing\")] public void Bad(int x) { } }",
                "MemberData(\"Missing\")",
                "MemberData(\"Missing\")",
                "N.C.Bad"
            },
            {
                "DRTEST010",
                "public class C { public IEnumerable<object[]> Rows => []; [Theory] [MemberData(nameof(Rows))] public void Bad(int x) { } }",
                "MemberData(nameof(Rows))",
                "MemberData(nameof(Rows))",
                "N.C.Bad"
            },
            {
                "DRTEST010",
                "public class C { public static int Rows => 1; [Theory] [MemberData(nameof(Rows))] public void Bad(int x) { } }",
                "MemberData(nameof(Rows))",
                "MemberData(nameof(Rows))",
                "N.C.Bad"
            },
            { "DRTEST011", "public class C { [Fact] public int Bad() => 1; }", "Bad()", "Bad", "N.C.Bad" },
            { "DRTEST012", "public class C { [Fact] public void Bad(int x) { } }", "Bad(", "Bad", "N.C.Bad" },
            { "DRTEST013", "public struct C { [Fact] public void Bad() { } }", "Bad()", "Bad", "N.C.Bad" },
            { "DRTEST013", "public record struct C { [Fact] public void Bad() { } }", "Bad()", "Bad", "N.C.Bad" },
            {
                "DRTEST014",
                "internal static class MicrosoftTestingPlatformEntryPoint { }",
                "class MicrosoftTestingPlatformEntryPoint",
                "MicrosoftTestingPlatformEntryPoint",
                "N.MicrosoftTestingPlatformEntryPoint.Main"
            },
        };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Each_unsupported_shape_is_its_error(string id, string snippet, string context, string located, string method)
    {
        string source = "namespace N;\n\n" + snippet + "\n" + Healthy;
        GeneratorRun run = GeneratorHarness.Run(OutputKind.DynamicallyLinkedLibrary, platform: true, source);

        Diagnostic diagnostic = Assert.Single(run.GeneratorDiagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("Source0.cs", diagnostic.Location.GetLineSpan().Path);
        int start = source.IndexOf(context, StringComparison.Ordinal) + context.IndexOf(located, StringComparison.Ordinal);
        Assert.Equal(new TextSpan(start, located.Length), diagnostic.Location.SourceSpan);

        Assert.NotNull(run.Cases);
        Assert.DoesNotContain(run.Cases, c => c.Id == method || c.Id.StartsWith(method + "[", StringComparison.Ordinal));
        Assert.Equal(["N.Ok.Fine"], run.Cases.Select(c => c.Id));
    }

    [Fact]
    public void A_method_is_never_dropped()
    {
        const string source = """
            namespace N;

            public class C
            {
                [Fact]
                public void First() { }

                [Fact]
                public void Second() { }
            }
            """;
        CSharpCompilation compilation = CallSiteCensus.Compile("Dropped", [("a.cs", source)], ["Darkraise.Testing"]);
        TestCase first = Case("N.C.First");
        TestCase second = Case("N.C.Second");

        Assert.Equal(["N.C.Second"], GeneratorHarness.Dropped(compilation, [first], []));
        Assert.Empty(GeneratorHarness.Dropped(compilation, [first, second], []));

        SyntaxTree tree = compilation.SyntaxTrees.Single(t => t.FilePath == "a.cs");
        TextSpan span = new(source.IndexOf("Second", StringComparison.Ordinal), "Second".Length);
        Diagnostic located = Diagnostic.Create(Diagnostics.All[0], Location.Create(tree, span));
        Assert.Empty(GeneratorHarness.Dropped(compilation, [first], [located]));
    }

    [Fact]
    public void The_harness_checks_every_run()
    {
        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
            GeneratorHarness.RunWith(
                new EmptyRegistryGenerator(),
                "Darkraise.Testing",
                OutputKind.DynamicallyLinkedLibrary,
                """
                namespace N;

                public class C
                {
                    [Fact]
                    public void M() { }
                }
                """
            )
        );
        Assert.Contains("N.C.M", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_release_file_lists_every_id()
    {
        string path = Path.Combine(
            CallSiteCensus.RepositoryRoot(),
            "src",
            "Darkraise.Testing.Generators",
            "AnalyzerReleases.Unshipped.md"
        );
        List<(string Id, string Severity)> rows =
        [
            .. File.ReadAllLines(path)
                .Where(line => line.StartsWith("DRTEST", StringComparison.Ordinal))
                .Select(line => line.Split('|').Select(cell => cell.Trim()).ToArray())
                .Select(cells => (cells[0], cells[2])),
        ];

        var descriptors = Diagnostics
            .All.Concat(new AsyncAssertionAnalyzer().SupportedDiagnostics)
            .OrderBy(d => d.Id, StringComparer.Ordinal);
        Assert.Equal(descriptors.Select(d => (d.Id, "Error")), rows);
        Assert.All(descriptors, d => Assert.Equal(DiagnosticSeverity.Error, d.DefaultSeverity));
    }

    private static TestCase Case(string id) => new() { Id = id, Body = _ => default };

    private sealed class EmptyRegistryGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterPostInitializationOutput(output =>
                output.AddSource(
                    "DarkraiseTestRegistry.g.cs",
                    """
                    internal static class DarkraiseTestRegistry
                    {
                        public static global::System.Collections.Generic.List<global::Darkraise.Testing.Running.TestCase> Build() =>
                            new();
                    }
                    """
                )
            );
    }
}
