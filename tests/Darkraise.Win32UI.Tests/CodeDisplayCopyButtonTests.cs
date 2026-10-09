namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// C-15, the state half: code.md copy-button states — rest is a GHOST button (no fill, no
/// border, ForegroundMuted icon); hover fills one step above the block's own SurfaceSunken plate
/// (Surface2) with the icon rising to Foreground; pressed is one further step (Surface3),
/// cleared on release. The size/tooltip/reveal/confirmation halves of C-15 stay open.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayCopyButtonTests
{
    public CodeDisplayCopyButtonTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor() =>
        new()
        {
            Code = "abc",
            Width = 600,
            Height = 400,
            ClipboardSet = _ => true, // never touch the real clipboard from the parallel suite
        };

    private static RecordingDrawingContext Render(CodeDisplay cd)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);
        return ctx;
    }

    private static (int X, int Y) Center(CodeDisplay cd)
    {
        var r = cd.CopyButtonRectForTest();
        return ((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
    }

    [Fact]
    public void Rest_IsGhost_NoFillNoBorder_MutedIcon()
    {
        var cd = Editor();
        var ctx = Render(cd);
        var t = ThemeManager.Current;

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.ForegroundMuted);
    }

    [Fact]
    public void Hover_FillsSurface2_IconRisesToForeground()
    {
        var cd = Editor();
        Render(cd); // arrange so the button rect is valid
        var (x, y) = Center(cd);
        cd.OnMouseMove(x, y);

        var ctx = Render(cd);
        var t = ThemeManager.Current;

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == t.Surface2);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.Foreground);
    }

    [Fact]
    public void Pressed_FillsSurface3_AndClearsOnRelease()
    {
        var cd = Editor();
        Render(cd);
        var (x, y) = Center(cd);
        cd.OnMouseMove(x, y);
        cd.OnMouseDown(MouseButton.Left, x, y);

        var t = ThemeManager.Current;
        Assert.Contains(Render(cd).Rects, r => r.Op == "FillRoundedRect" && r.Color == t.Surface3);

        cd.OnMouseUp(MouseButton.Left, x, y);
        Assert.DoesNotContain(Render(cd).Rects, r => r.Op == "FillRoundedRect" && r.Color == t.Surface3);
    }
}
