using System.Collections.Immutable;
using System.Globalization;
using Darkraise.Win32UI.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Darkraise.Win32UI.Tests.Generators;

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
    /// <param name="assemblyName">
    /// DRUI020 gates on the compilation's assembly name as well as the path, so the default here
    /// must be the real target assembly or every positive test would silently pass for the wrong
    /// reason. Overridden only by the negative test that pins the assembly gate itself.
    /// </param>
    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(
        string source,
        string path,
        string assemblyName = "Darkraise.Win32UI"
    )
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

        Assert.Contains(diagnostics, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("color"));
        Assert.Contains(diagnostics, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("font-family"));
        Assert.Contains(diagnostics, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("duration"));
        Assert.True(diagnostics.All(d => d.Severity == DiagnosticSeverity.Warning), "DRUI020 must report at Warning, not Error.");
    }

    /// <summary>
    /// Arrow-expression-bodied members are the shape LiteralBaselineTests Pattern 5 pins as
    /// <c>=&gt;\s*10f</c> (e.g. <c>HoverCard.EnterSlideDistance =&gt; 10f</c>). DRUI020 must catch them
    /// or it is not the superset of the Task 8.1 ratchet it claims to be — the ratchet retires once
    /// this analyzer lands, so a gap here is real coverage loss at the 8.2b error-flip.
    /// </summary>
    [Fact]
    public async Task FiresOnArrowBodiedLiterals_ClassifiedByEnclosingMemberName()
    {
        const string source = """
            namespace TestControls;

            public class SampleControl
            {
                protected virtual float EnterSlideDistance => 10f;

                protected virtual int CloseGraceMs => 300;

                // Neither name reads as a token position — must NOT fire.
                protected virtual float EffectOpacity => 1f;

                protected virtual uint GetWindowExStyle() => 0;
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Controls/SampleControl.cs");

        Assert.Equal(2, diagnostics.Length);
        Assert.Contains(diagnostics, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("size"));
        Assert.Contains(diagnostics, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("duration"));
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

    /// <summary>
    /// Darkraise.Win32UI.Tests and Darkraise.Win32UIDemo both reference this analyzer project for their
    /// .draml views, so ThemeLiteralAnalyzer really does run against their compilations. They emit
    /// no DRUI020 today only because neither happens to have a Controls/ or Builder/ path — which
    /// is incidental, not containment. The assembly-name gate makes it deliberate, so adding such a
    /// folder to either project can't start breaking the build once 8.2b flips this to error.
    /// </summary>
    [Fact]
    public async Task StaysSilent_ForControlsPath_InNonWin32UiAssembly()
    {
        const string source = """
            using Darkraise.Win32UI.Graphics;

            namespace TestControls;

            public class SampleControl
            {
                public static readonly Color BadColor = new Color(255, 0, 0);
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Controls/SampleControl.cs", assemblyName: "Darkraise.Win32UI.Tests");

        Assert.Empty(diagnostics);
    }

    /// <summary>
    /// The structural rules resolve their target types semantically (<c>GetTypeInfo</c>) rather than
    /// by matching the written type name, so they must hold for target-typed <c>new(...)</c> and for
    /// <c>Color.FromArgb</c>'s packed-int overload just as they do for a spelled-out constructor.
    /// </summary>
    [Fact]
    public async Task FiresOnStructuralTypes_PaddingCornerRadiusAndFromArgb()
    {
        const string source = """
            using Darkraise.Win32UI.Graphics;
            using Darkraise.Win32UI.Layout;

            namespace TestControls;

            public class SampleControl
            {
                public Padding Pad { get; } = new Padding(16, 8);

                // Target-typed new — the written type name is absent entirely.
                public CornerRadius Corner { get; } = new(6f, 6f, 6f, 6f);

                public Color Packed { get; } = Color.FromArgb(unchecked((int)0xFF336699));

                // Forwarding, not a literal — must NOT fire.
                public Color Forwarded(Color source) => new Color(source.R, source.G, source.B);
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Controls/SampleControl.cs");

        Assert.Equal(2, diagnostics.Count(d => d.GetMessage(CultureInfo.InvariantCulture).Contains("padding/gap")));
        Assert.Equal(4, diagnostics.Count(d => d.GetMessage(CultureInfo.InvariantCulture).Contains("radius")));
        Assert.Single(diagnostics, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("color"));
    }

    [Fact]
    public async Task FiresOnSwitchArm_ClassifiedByEnclosingMemberName()
    {
        const string source = """
            namespace TestControls;

            public enum BadgeSize
            {
                Sm,
                Md,
                Lg,
            }

            public class SampleControl
            {
                // Enclosing member reads as a font size, so the arms bucket as font-size — not the
                // raw "size" hint word.
                public float FontSizeFor(BadgeSize size) =>
                    size switch
                    {
                        BadgeSize.Sm => 10f,
                        BadgeSize.Lg => 14f,
                        _ => 12f,
                    };
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Controls/SampleControl.cs");

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Contains("font-size", d.GetMessage(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Regression pin for the real Badge.cs:382 shape: the switch is assigned to a local whose name
    /// (<c>d</c>) classifies as nothing, so a classifier that consults only the innermost enclosing
    /// name gives up and misses it — even though the method it sits in is named <c>OverlaySize</c>.
    /// LiteralBaselineTests Pattern 5 pins that site, so missing it breaks the superset contract.
    /// </summary>
    [Fact]
    public async Task FiresOnSwitchArm_AssignedToUnclassifiableLocal_InDimensionNamedMethod()
    {
        const string source = """
            namespace TestControls;

            public enum BadgeSize
            {
                Sm,
                Lg,
            }

            public class SampleControl
            {
                public BadgeSize Size { get; set; }

                private (float W, float H) OverlaySize()
                {
                    float d = Size switch
                    {
                        BadgeSize.Sm => 8f,
                        BadgeSize.Lg => 12f,
                        _ => 10f,
                    };
                    return (d, d);
                }
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, "Controls/SampleControl.cs");

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Contains("size", d.GetMessage(CultureInfo.InvariantCulture)));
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
                    var openDelay = System.TimeSpan.FromMilliseconds(ThemeTokens.MotionOpenMs);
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
