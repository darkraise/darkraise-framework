namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The render-only visual aids on <see cref="CodeDisplay"/>: whitespace markers, indentation guides, and
/// column rulers. The painting itself is verified by the screenshot harness; these tests cover the
/// configuration surface and the indent-guide depth logic (which decides how many guides a line shows,
/// including how blank lines continue the indentation of their neighbours).
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayVisualGuidesTests
{
    public CodeDisplayVisualGuidesTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Viewer(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
        };

    // ── Configuration surface ──

    [Fact]
    public void ShowWhitespace_DefaultsFalse()
    {
        Assert.False(Viewer("a").ShowWhitespace);
    }

    [Fact]
    public void ShowIndentGuides_DefaultsFalse()
    {
        Assert.False(Viewer("a").ShowIndentGuides);
    }

    [Fact]
    public void Rulers_DefaultsEmpty()
    {
        Assert.Empty(Viewer("a").Rulers);
    }

    [Fact]
    public void Rulers_AreSortedDeduplicatedAndPositive()
    {
        var cd = Viewer("a");
        cd.Rulers = [120, 80, 80, -5, 0];
        Assert.Equal([80, 120], cd.Rulers);
    }

    [Fact]
    public void Rulers_NullClears()
    {
        var cd = Viewer("a");
        cd.Rulers = [80];
        cd.Rulers = null!;
        Assert.Empty(cd.Rulers);
    }

    // ── Indent-guide depth ──

    [Fact]
    public void IndentGuideWidth_NonBlank_IsLeadingVisualWidth()
    {
        var cd = Viewer("        x"); // 8 leading spaces
        Assert.Equal(8, cd.DebugIndentGuideWidth(0));
    }

    [Fact]
    public void IndentGuideWidth_Tab_ExpandsToTabStop()
    {
        var cd = Viewer("\tx"); // one tab, default TabSize 4
        Assert.Equal(4, cd.DebugIndentGuideWidth(0));
    }

    [Fact]
    public void IndentGuideWidth_NotIndented_IsZero()
    {
        var cd = Viewer("abc");
        Assert.Equal(0, cd.DebugIndentGuideWidth(0));
    }

    [Fact]
    public void IndentGuideWidth_BlankLine_ContinuesNeighbourMinimum()
    {
        var cd = Viewer("    a\n\n        b"); // lines: 4-space, blank, 8-space
        Assert.Equal(4, cd.DebugIndentGuideWidth(1));
    }

    [Fact]
    public void IndentGuideWidth_BlankAtTop_IsZero()
    {
        var cd = Viewer("\n    b"); // no non-blank line above
        Assert.Equal(0, cd.DebugIndentGuideWidth(0));
    }

    [Fact]
    public void IndentGuideWidth_BlankAtBottom_IsZero()
    {
        var cd = Viewer("    a\n"); // trailing blank line, nothing indented below
        Assert.Equal(0, cd.DebugIndentGuideWidth(1));
    }

    [Fact]
    public void IndentGuideWidth_AllBlank_IsZero()
    {
        var cd = Viewer("\n\n");
        Assert.Equal(0, cd.DebugIndentGuideWidth(1));
    }
}
