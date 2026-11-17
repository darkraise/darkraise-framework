namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Diagnostics: a host pushes problems that render as squiggles + gutter markers, surface on hover, and are
/// navigable with F8 / Shift+F8. The rendering is verified by inspection; here the model, hover, and navigation.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayDiagnosticsTests
{
    private const int F8 = 0x77;

    public CodeDisplayDiagnosticsTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
        };

    private static Diagnostic D(int line, int sc, int ec, DiagnosticSeverity sev, string msg) =>
        new()
        {
            Line = line,
            StartColumn = sc,
            EndColumn = ec,
            Severity = sev,
            Message = msg,
        };

    [Fact]
    public void SetDiagnostics_StoresSortedByLine()
    {
        var cd = Editor("aaa\nbbb\nccc");
        cd.SetDiagnostics([D(2, 0, 3, DiagnosticSeverity.Error, "c"), D(0, 0, 3, DiagnosticSeverity.Warning, "a")]);
        Assert.Equal(2, cd.Diagnostics.Count);
        Assert.Equal(0, cd.Diagnostics[0].Line);
        Assert.Equal(2, cd.Diagnostics[1].Line);
    }

    [Fact]
    public void DiagnosticAt_CoversItsSpanOnly()
    {
        var cd = Editor("hello world");
        cd.SetDiagnostics([D(0, 1, 4, DiagnosticSeverity.Error, "oops")]);
        Assert.NotNull(cd.DebugDiagnosticAt(0, 1)); // start (inclusive)
        Assert.NotNull(cd.DebugDiagnosticAt(0, 3)); // inside
        Assert.Null(cd.DebugDiagnosticAt(0, 4)); // end is EXCLUSIVE
        Assert.Null(cd.DebugDiagnosticAt(0, 6)); // past the span
        Assert.Null(cd.DebugDiagnosticAt(1, 2)); // different line
    }

    [Fact]
    public void DiagnosticAt_ZeroWidthSpan_CoversStartColumn()
    {
        var cd = Editor("hello");
        cd.SetDiagnostics([D(0, 3, 3, DiagnosticSeverity.Error, "here")]); // empty span, widened to one cell
        Assert.NotNull(cd.DebugDiagnosticAt(0, 3));
        Assert.Null(cd.DebugDiagnosticAt(0, 4));
    }

    [Fact]
    public void DiagnosticAt_MostSevereWins()
    {
        var cd = Editor("hello world");
        cd.SetDiagnostics([D(0, 0, 5, DiagnosticSeverity.Warning, "w"), D(0, 2, 3, DiagnosticSeverity.Error, "e")]);
        Assert.Equal(DiagnosticSeverity.Error, cd.DebugDiagnosticAt(0, 2)!.Severity);
    }

    [Fact]
    public void Diagnostic_ShowsOnHover()
    {
        var cd = Editor("oops here");
        cd.SetDiagnostics([D(0, 0, 4, DiagnosticSeverity.Error, "bad thing")]);
        var info = cd.DebugHoverAt(0, 1);
        Assert.NotNull(info);
        Assert.Equal("bad thing", info!.Content);
        Assert.Equal("Error", info.Title);
    }

    [Fact]
    public void Diagnostic_WithoutHeader_ShowsItsCodeBoldInProse_AndCarriesItsSeverity()
    {
        var cd = Editor("oops here");
        cd.DiagnosticHoverHeader = false;
        cd.SetDiagnostics([
            new()
            {
                Line = 0,
                StartColumn = 0,
                EndColumn = 4,
                Severity = DiagnosticSeverity.Error,
                Message = "The name 'oops' does not exist",
                Code = "CS0103",
                Source = "C#",
            },
            D(0, 5, 9, DiagnosticSeverity.Warning, "no code"),
        ]);

        var info = cd.DebugHoverAt(0, 1)!;
        Assert.Null(info.Title);
        Assert.Equal("**CS0103** The name 'oops' does not exist", info.Content);
        Assert.True(info.ProseContent);
        Assert.Equal(DiagnosticSeverity.Error, info.Severity);
        Assert.Equal("no code", cd.DebugHoverAt(0, 6)!.Content);
    }

    [Fact]
    public void NextDiagnostic_NavigatesAndWraps()
    {
        var cd = Editor("a\nb\nc\nd\ne");
        cd.SetDiagnostics([D(1, 0, 1, DiagnosticSeverity.Error, "x"), D(3, 0, 1, DiagnosticSeverity.Warning, "y")]);
        cd.NextDiagnostic();
        Assert.Equal(1, cd.CaretLine);
        cd.NextDiagnostic();
        Assert.Equal(3, cd.CaretLine);
        cd.NextDiagnostic();
        Assert.Equal(1, cd.CaretLine); // wrapped
    }

    [Fact]
    public void PreviousDiagnostic_WrapsToLast()
    {
        var cd = Editor("a\nb\nc\nd\ne");
        cd.SetDiagnostics([D(1, 0, 1, DiagnosticSeverity.Error, "x"), D(3, 0, 1, DiagnosticSeverity.Warning, "y")]);
        cd.PreviousDiagnostic(); // from (0,0) wraps to the last
        Assert.Equal(3, cd.CaretLine);
    }

    [Fact]
    public void F8_GoesToNextDiagnostic()
    {
        var cd = Editor("a\nb\nc");
        cd.SetDiagnostics([D(2, 0, 1, DiagnosticSeverity.Error, "x")]);
        cd.HandleKey(F8, false, false);
        Assert.Equal(2, cd.CaretLine);
    }

    [Fact]
    public void ClearDiagnostics_RemovesAll()
    {
        var cd = Editor("a");
        cd.SetDiagnostics([D(0, 0, 1, DiagnosticSeverity.Error, "x")]);
        cd.ClearDiagnostics();
        Assert.Empty(cd.Diagnostics);
    }

    [Fact]
    public void Hover_TitleIncludesSource()
    {
        var cd = Editor("oops here");
        cd.SetDiagnostics([
            new()
            {
                Line = 0,
                StartColumn = 0,
                EndColumn = 4,
                Severity = DiagnosticSeverity.Warning,
                Message = "m",
                Source = "eslint",
            },
        ]);
        Assert.Equal("Warning (eslint)", cd.DebugHoverAt(0, 1)!.Title);
    }

    [Fact]
    public void Hover_ShowsForDiagnosticOnWhitespace()
    {
        var cd = Editor("  x"); // diagnostic over the leading spaces
        cd.SetDiagnostics([D(0, 0, 2, DiagnosticSeverity.Error, "bad indent")]);
        cd.DebugShowHover(0, 0);
        Assert.True(cd.DebugHoverActive);
    }

    [Fact]
    public void ClearDiagnostics_DismissesDiagnosticHover()
    {
        var cd = Editor("oops");
        cd.SetDiagnostics([D(0, 0, 4, DiagnosticSeverity.Error, "x")]);
        cd.DebugShowHover(0, 1);
        Assert.True(cd.DebugHoverActive);
        cd.ClearDiagnostics();
        Assert.False(cd.DebugHoverActive);
    }
}
