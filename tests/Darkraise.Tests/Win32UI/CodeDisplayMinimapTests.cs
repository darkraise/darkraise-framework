namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Minimap: a right-strip overview. The drawing is verified by inspection; these cover the toggle and the
/// y→line mapping used for click-to-scroll.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayMinimapTests
{
    public CodeDisplayMinimapTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
        };

    [Fact]
    public void ShowMinimap_DefaultsFalse()
    {
        Assert.False(Editor("a").ShowMinimap);
    }

    [Fact]
    public void Minimap_TopMapsToFirstLine()
    {
        var cd = Editor(string.Join('\n', System.Linq.Enumerable.Range(0, 200).Select(i => "line " + i)));
        cd.ShowMinimap = true;
        Assert.Equal(0, cd.DebugMinimapLineAt(-100000)); // far above → clamped to first line
    }

    [Fact]
    public void Minimap_BottomMapsToLastLine()
    {
        var cd = Editor(string.Join('\n', System.Linq.Enumerable.Range(0, 200).Select(i => "line " + i)));
        cd.ShowMinimap = true;
        Assert.Equal(199, cd.DebugMinimapLineAt(100000)); // far below → clamped to last line
    }
}
