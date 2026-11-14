using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Win32UI.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Darkraise.Win32UI.Tests.Generators;

// DRUI020 in a consumer assembly: silent unless build_property.DarkraiseThemeLiteralAnalysis is true, then every file
// is analyzed and [ThemeExempt] still exempts.
public class ThemeLiteralConsumerTests
{
    private static readonly IReadOnlyList<MetadataReference> References = BuildReferences();

    private const string Source = """
        using Darkraise.Win32UI.Graphics;

        namespace Consumer.History;

        public class HistoryView
        {
            private static readonly Color Lane = new Color(255, 0, 0);

            protected virtual int CloseGraceMs => 300;
        }
        """;

    private const string ExemptSource = """
        using Darkraise.Win32UI.Graphics;
        using Darkraise.Win32UI.Theming;

        namespace Consumer.Theming;

        [ThemeExempt("the app's palette: the one place its colour literals live")]
        public static class Palette
        {
            public static readonly Color Lane = new Color(255, 0, 0);
        }
        """;

    private static List<MetadataReference> BuildReferences()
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

    private static async Task<ImmutableArray<Diagnostic>> RunAsync(string source, string path, string assemblyName, string? optIn)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: path);
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [tree],
            References,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );
        var compileErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(compileErrors.Count == 0, "Sample must compile cleanly: " + string.Join("\n", compileErrors));

        var globals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (optIn is not null)
            globals["build_property.DarkraiseThemeLiteralAnalysis"] = optIn;
        var options = new AnalyzerOptions([], new GlobalOptionsProvider(globals));
        var diagnostics = await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ThemeLiteralAnalyzer()), options)
            .GetAnalyzerDiagnosticsAsync();
        return diagnostics.Where(d => d.Id == ThemeLiteralAnalyzer.DiagnosticId).ToImmutableArray();
    }

    [Fact]
    public async Task An_opted_in_consumer_is_analyzed_in_every_folder()
    {
        var diagnostics = await RunAsync(Source, "History/HistoryView.cs", "Consumer", "true");

        // One per raw literal: the three colour channels and the duration.
        Assert.Equal(4, diagnostics.Length);
        Assert.Equal(3, diagnostics.Count(d => d.GetMessage(CultureInfo.InvariantCulture).Contains("color")));
        Assert.Single(diagnostics, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("duration"));
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("")]
    public async Task A_consumer_that_has_not_opted_in_is_not_analyzed(string? optIn)
    {
        var diagnostics = await RunAsync(Source, "Controls/HistoryView.cs", "Consumer", optIn);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task The_opt_in_value_is_read_case_insensitively()
    {
        var diagnostics = await RunAsync(Source, "History/HistoryView.cs", "Consumer", " True ");

        Assert.Equal(4, diagnostics.Length);
    }

    [Fact]
    public async Task ThemeExempt_exempts_a_type_in_an_opted_in_consumer()
    {
        var diagnostics = await RunAsync(ExemptSource, "Theming/Palette.cs", "Consumer", "true");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task The_framework_keeps_its_Controls_and_Builder_scope_when_the_property_is_set()
    {
        var outside = await RunAsync(Source, "Theming/HistoryView.cs", "Darkraise.Win32UI", "true");
        var inside = await RunAsync(Source, "Controls/HistoryView.cs", "Darkraise.Win32UI", null);

        Assert.Empty(outside);
        Assert.Equal(4, inside.Length);
    }

    private sealed class GlobalOptionsProvider(Dictionary<string, string> globals) : AnalyzerConfigOptionsProvider
    {
        private static readonly AnalyzerConfigOptions None = new Options([]);

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(globals);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => None;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => None;
    }

    private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
    }
}
