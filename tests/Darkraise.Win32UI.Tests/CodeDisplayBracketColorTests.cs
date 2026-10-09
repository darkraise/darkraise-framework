namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Bracket-pair colorization. The painting is verified by the screenshot harness; these tests cover the
/// per-line nesting-depth computation that assigns each bracket its colour (code-position brackets only —
/// brackets inside strings/comments don't count).
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayBracketColorTests
{
    public CodeDisplayBracketColorTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code, CodeLanguage lang = CodeLanguage.PlainText) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
        };

    [Fact]
    public void BracketColorization_DefaultsOn()
    {
        Assert.True(Editor("a").BracketColorization);
    }

    [Fact]
    public void Depths_OpenIncrementsNextLine()
    {
        var cd = Editor("{\n  a\n}");
        Assert.Equal([0, 1, 1], cd.DebugLineStartDepths().ToArray());
    }

    [Fact]
    public void Depths_NestedBrackets()
    {
        var cd = Editor("{[\n]}");
        Assert.Equal([0, 2], cd.DebugLineStartDepths().ToArray());
    }

    [Fact]
    public void Depths_UnbalancedCloseClampsAtZero()
    {
        var cd = Editor("}\na");
        Assert.Equal([0, 0], cd.DebugLineStartDepths().ToArray());
    }

    [Fact]
    public void Depths_IgnoreBracketsInStrings()
    {
        var cd = Editor("a\n\"{\"\nb", CodeLanguage.CSharp); // the { is inside a string literal
        Assert.Equal([0, 0, 0], cd.DebugLineStartDepths().ToArray());
    }

    [Fact]
    public void Depths_RecomputeAfterEdit()
    {
        var cd = new CodeDisplay
        {
            Code = "a\nb",
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        Assert.Equal([0, 0], cd.DebugLineStartDepths().ToArray());
        cd.OnChar('{'); // now "{a\nb"
        Assert.Equal([0, 1], cd.DebugLineStartDepths().ToArray());
    }
}
