using System.Collections.Immutable;
using Darkraise.Testing.Generators;
using Darkraise.Tests.Testing.Census;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Darkraise.Tests.Testing.Generators;

public sealed class SuppressorTests
{
    private const string Source = """
        namespace Other
        {
            public sealed class FactAttribute : System.Attribute { }
        }

        namespace N
        {
            public class SlowFactAttribute : FactAttribute { }

            public class C
            {
                [Fact]
                public void AFact() { }

                [Theory]
                [InlineData(1)]
                public void ATheory(int value) { }

                [SlowFact]
                public void ADerivedFact() { }

                [Other.Fact]
                public void AForeignFact() { }

                public void AHelper() { }
            }
        }
        """;

    [Fact]
    public void The_suppressor_hides_member_can_be_static_on_test_methods_only()
    {
        Dictionary<string, bool> suppressed = SuppressedByMethod();

        Assert.Equal(
            new Dictionary<string, bool>
            {
                ["AFact"] = true,
                ["ATheory"] = true,
                ["ADerivedFact"] = true,
                ["AForeignFact"] = false,
                ["AHelper"] = false,
            },
            suppressed
        );
    }

    [Fact]
    public void The_suppressor_names_only_member_can_be_static()
    {
        SuppressionDescriptor descriptor = Assert.Single(new TestMethodSuppressor().SupportedSuppressions);

        Assert.Equal("CA1822", descriptor.SuppressedDiagnosticId);
    }

    private static Dictionary<string, bool> SuppressedByMethod()
    {
        CSharpCompilation empty = CallSiteCensus.Compile("Darkraise.Testing.Snippet", [], ["Darkraise.Testing"]);
        CSharpCompilation compilation = empty.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(Source, (CSharpParseOptions)empty.SyntaxTrees[0].Options, "Source.cs")
        );
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        CompilationWithAnalyzers analyzed = compilation.WithAnalyzers(
            [new MemberCanBeStatic(), new TestMethodSuppressor()],
            new CompilationWithAnalyzersOptions(
                new AnalyzerOptions([]),
                onAnalyzerException: null,
                concurrentAnalysis: false,
                logAnalyzerExecutionTime: false,
                reportSuppressedDiagnostics: true
            )
        );
        ImmutableArray<Diagnostic> diagnostics = analyzed.GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        return diagnostics
            .Where(d => d.Id == "CA1822")
            .ToDictionary(
                d => d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan),
                d => d.IsSuppressed,
                StringComparer.Ordinal
            );
    }

    // Stands in for the analyzer of the .NET SDK: CA1822 at the name of every instance method of class C. The rules
    // for shipped analyzers do not apply to a test double that must reuse the SDK rule's id.
#pragma warning disable RS1029, RS1036, RS1041, RS2008
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class MemberCanBeStatic : DiagnosticAnalyzer
    {
        private static readonly DiagnosticDescriptor Rule = new(
            "CA1822",
            "Mark members as static",
            "Member '{0}' does not access instance data and can be marked as static",
            "Performance",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSymbolAction(
                symbol =>
                {
                    if (
                        symbol.Symbol is IMethodSymbol { IsStatic: false, MethodKind: MethodKind.Ordinary } method
                        && method.ContainingType.Name == "C"
                    )
                        symbol.ReportDiagnostic(Diagnostic.Create(Rule, method.Locations[0], method.Name));
                },
                SymbolKind.Method
            );
        }
    }
#pragma warning restore RS1029, RS1036, RS1041, RS2008
}
