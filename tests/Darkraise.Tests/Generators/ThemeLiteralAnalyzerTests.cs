using System.Collections.Immutable;
using Darkraise.Win32UI.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Darkraise.Tests.Generators;

/// <summary>
/// TDD coverage for the DRUI020 analyzer (design-polish roadmap Task 8.2a): fires on raw literals
/// in a Controls/**-scoped file, stays silent when the same shapes read from ThemeTokens instead,
/// and stays silent when the flagged member carries <see cref="Darkraise.Win32UI.Theming.ThemeExemptAttribute"/>.
/// </summary>
public class ThemeLiteralAnalyzerTests
{
    private static readonly IReadOnlyList<MetadataReference> References = BuildReferences();

    private static IReadOnlyList<MetadataReference> BuildReferences()
    {
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Darkraise.Win32UI.Controls.Control).Assembly.Location),
        };
        references.AddRange(
            Directory
                .GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "System*.dll")
                .Where(p => !p.Contains("Native"))
                .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
        );
        return references;
    }

    /// <param name="path">
    /// Must contain "/Controls/" or "/Builder/" to fall inside DRUI020's scope gate — files outside
    /// that scope (e.g. "Theming/Sample.cs") are a deliberate negative control for the scope gate
    /// itself, not just the literal/token/exempt distinction.
    /// </param>
    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(string source, string path)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: path);
        var compilation = CSharpCompilation.Create(
            "ThemeLiteralAnalyzerTests",
            [tree],
            References,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        var compileErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(compileErrors.Count == 0, "Sample must compile cleanly: " + string.Join("\n", compileErrors));

        var withAnalyzers = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ThemeLiteralAnalyzer()));
        var diagnostics = await withAnalyzers.GetAnalyzerDiagnosticsAsync();
        return diagnostics.Where(d => d.Id == ThemeLiteralAnalyzer.DiagnosticId).ToImmutableArray();
    }

    [Fact]
    public async Task FiresOnRawLiterals_InControlsScope()
    {
        const string source = """
            using Darkraise.Win32UI.Graphics;

            namespace TestControls;

            public class SampleControl
            {
                private static readonly Color BadColor = new Color(255, 0, 0);

                public void Paint()
                {
                    var fontFamily = "Consolas";
                    var openDelay = System.TimeSpan.FromMilliseconds(180);
                }
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Controls/SampleControl.cs");

        Assert.Contains(diagnostics, d => d.GetMessage().Contains("color"));
        Assert.Contains(diagnostics, d => d.GetMessage().Contains("font-family"));
        Assert.Contains(diagnostics, d => d.GetMessage().Contains("duration"));
        Assert.True(diagnostics.All(d => d.Severity == DiagnosticSeverity.Warning), "DRUI020 must report at Warning, not Error.");
    }

    [Fact]
    public async Task StaysSilent_OutsideControlsAndBuilderScope()
    {
        // Same offending shape as the positive test, but the file path is outside Controls/**
        // and Builder/** (e.g. a Theming/** file) — DRUI020 must not fire there at all.
        const string source = """
            using Darkraise.Win32UI.Graphics;

            namespace TestTheming;

            public class SampleTokenDefinition
            {
                public static readonly Color RawSeed = new Color(255, 0, 0);
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Theming/SampleTokenDefinition.cs");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task StaysSilent_OnTokenBasedValues()
    {
        const string source = """
            using Darkraise.Win32UI.Theming;

            namespace TestControls;

            public class SampleControl
            {
                private static readonly Darkraise.Win32UI.Graphics.Color GoodColor = ThemeManager.Current.Primary.Base;

                public void Paint()
                {
                    var fontFamily = ThemeManager.Current.FontFamily;
                    var openDelay = System.TimeSpan.FromMilliseconds(ThemeManager.Current.MotionOpenMs);
                }
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Controls/SampleControl.cs");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task StaysSilent_WhenThemeExemptApplied()
    {
        const string source = """
            using Darkraise.Win32UI.Graphics;
            using Darkraise.Win32UI.Theming;

            namespace TestControls;

            public class SampleControl
            {
                [ThemeExempt("1px hairline — design-system.md §12 sanctioned exception")]
                private static readonly Color HairlineColor = new Color(0, 0, 0, 26);
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Controls/SampleControl.cs");

        Assert.Empty(diagnostics);
    }
}
