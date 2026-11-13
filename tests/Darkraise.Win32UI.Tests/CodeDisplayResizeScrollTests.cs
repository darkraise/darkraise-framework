namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A caret moved in code after the editor was resized, before it paints again, scrolls against the new size: the
/// layout is only recomputed on paint, so the old view height would leave the target line partly below the edge.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayResizeScrollTests
{
    public CodeDisplayResizeScrollTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static readonly string Lines = string.Join("\n", Enumerable.Range(1, 40).Select(i => "line " + i));

    private static CodeDisplay Editor(int height) =>
        new()
        {
            Code = Lines,
            Language = CodeLanguage.PlainText,
            Width = 600,
            Height = height,
        };

    [Fact]
    public void GoingToTheLastLine_AfterAShrink_ScrollsAsAnEditorLaidOutAtTheNewSize()
    {
        var resized = Editor(400);
        resized.LayoutForTest();
        resized.Height = 200;
        resized.GoToPosition(39, 0);

        var fresh = Editor(200);
        fresh.LayoutForTest();
        fresh.GoToPosition(39, 0);

        Assert.True(fresh.ScrollYForTest > 0, "the last line is below the first screen");
        Assert.Equal(fresh.ScrollYForTest, resized.ScrollYForTest);
    }
}
