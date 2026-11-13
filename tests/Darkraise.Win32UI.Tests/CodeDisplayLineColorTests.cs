namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>CodeDisplay.LineColor: a host's per-line foreground over the syntax colours. These tests read the colour the
/// paint path picks for each token (DebugTokenForeground shares PaintLine's helper).</summary>
[Collection("ThemeManager")]
public class CodeDisplayLineColorTests
{
    public CodeDisplayLineColorTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code, CodeLanguage lang) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
        };

    private static Graphics.Color[] Colours(CodeDisplay editor, int line) =>
        Enumerable.Range(0, editor.DebugTokenCount(line)).Select(i => editor.DebugTokenForeground(line, i)).ToArray();

    [Fact]
    public void LineColor_DefaultsToNull_AndLeavesTokenColoursUnchanged()
    {
        var editor = Editor("local x = 1\n-- c", CodeLanguage.Lua);
        Assert.Null(editor.LineColor);
        var before = new[] { Colours(editor, 0), Colours(editor, 1) };
        editor.LineColor = _ => null;
        Assert.Equal(before[0], Colours(editor, 0));
        Assert.Equal(before[1], Colours(editor, 1));
        Assert.True(before[0].Distinct().Count() > 1);
    }

    [Fact]
    public void LineColor_OverridesOnlyTheLinesItReturnsAColourFor()
    {
        var editor = Editor("out\nerr\ntrace", CodeLanguage.PlainText);
        var plain = Colours(editor, 0);
        editor.LineColor = i =>
            i switch
            {
                1 => ThemeColor.Destructive,
                2 => ThemeColor.Muted,
                _ => null,
            };
        Assert.Equal(plain, Colours(editor, 0));
        Assert.All(Colours(editor, 1), c => Assert.Equal(ThemeManager.Current.Destructive.Base, c));
        Assert.All(Colours(editor, 2), c => Assert.Equal(ThemeManager.Current.ForegroundMuted, c));
        Assert.NotEqual(ThemeManager.Current.Destructive.Base, plain[0]);
    }

    [Fact]
    public void LineColor_AppliesToEveryTokenOfALuaLine()
    {
        var editor = Editor("local x = 1", CodeLanguage.Lua);
        editor.LineColor = _ => ThemeColor.Destructive;
        var colours = Colours(editor, 0);
        Assert.True(colours.Length >= 3);
        Assert.All(colours, c => Assert.Equal(ThemeManager.Current.Destructive.Base, c));
    }
}
