namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Sticky scroll: the enclosing scope headers (less-indented ancestor lines whose region contains the top
/// visible line) are pinned. The render is verified by inspection; here the header computation.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayStickyScrollTests
{
    public CodeDisplayStickyScrollTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
        };

    // class → method → statement nesting (each level indented 4 more).
    private const string Sample = "class C\n    def m\n        a\n        b\n    def n\n        c";

    [Fact]
    public void StickyScroll_DefaultsFalse()
    {
        Assert.False(Editor(Sample).StickyScroll);
    }

    [Fact]
    public void Headers_AreTheEnclosingScopes()
    {
        var cd = Editor(Sample);
        // Top line is "b" (line 3): enclosing scopes are "class C" (0) and "def m" (1), outermost first.
        Assert.Equal([0, 1], cd.DebugStickyHeadersAt(3).ToArray());
    }

    [Fact]
    public void Headers_UpdateWithScopeChange()
    {
        var cd = Editor(Sample);
        // Top line is "c" (line 5): enclosing scopes are "class C" (0) and "def n" (4).
        Assert.Equal([0, 4], cd.DebugStickyHeadersAt(5).ToArray());
    }

    [Fact]
    public void Headers_EmptyAtTopOfFile()
    {
        var cd = Editor(Sample);
        Assert.Empty(cd.DebugStickyHeadersAt(0));
    }

    // Allman braces: the foldable region opens at the "{" line; sticky must show the declaration above it.
    [Fact]
    public void Headers_ShowDeclarationNotBrace_Allman()
    {
        var cd = Editor("class Foo\n{\n    void Bar()\n    {\n        x();\n    }\n}");
        // Top line is "x()" (line 4): pin "class Foo" (0) and "void Bar()" (2), not their "{" lines (1, 3).
        Assert.Equal([0, 2], cd.DebugStickyHeadersAt(4).ToArray());
    }

    // A wrapped multi-line signature: skip the continuation lines up to the declaration's first line.
    [Fact]
    public void Headers_SkipMultiLineSignature_Allman()
    {
        var cd = Editor("void M(\n    int a,\n    int b)\n{\n    body();\n}");
        Assert.Equal([0], cd.DebugStickyHeadersAt(4).ToArray()); // "void M(" at line 0, not the "{" (line 3)
    }

    // Same-indent multi-line signature (params NOT indented past the brace): climb to the declaration's first
    // line via the trailing ',' / '(' continuation, not the last parameter line. (Review finding 1/2.)
    [Fact]
    public void Headers_SameIndentSignature_ClimbsToDeclaration()
    {
        // Signature + brace all at indent 0; only the body is indented (so the brace is a foldable region).
        var cd = Editor("void M(\nint a,\nint b)\n{\n    body();\n}");
        Assert.Equal([0], cd.DebugStickyHeadersAt(4).ToArray()); // "void M(" (line 0), not "int b)" (line 2)
    }

    // The header count is capped at StickyMaxHeaders (5) even when more scopes enclose the top line.
    [Fact]
    public void Headers_CappedAtMax()
    {
        var cd = Editor("a:\n b:\n  c:\n   d:\n    e:\n     f:\n      g");
        var headers = cd.DebugStickyHeadersAt(6); // 6 enclosing scopes (lines 0..5) for "g"
        Assert.Equal(5, headers.Count);
    }
}
