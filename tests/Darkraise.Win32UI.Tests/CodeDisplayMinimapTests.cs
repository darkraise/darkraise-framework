namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Minimap: a right-strip overview. Most of the drawing (the per-line bars) is verified by inspection;
/// these cover the toggle, the y→line mapping used for click-to-scroll, and the viewport lens colour
/// (code.md: "viewport lens Surface3 at 50%").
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

    [Fact]
    public void ViewportLens_FillsWithSurface3At50Percent()
    {
        var cd = Editor(string.Join('\n', Enumerable.Range(0, 200).Select(i => "line " + i)));
        cd.ShowMinimap = true;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);
        var lensFill = ThemeManager.Current.Surface3.WithAlpha(128); // 50% named rule
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == lensFill);
    }
}
