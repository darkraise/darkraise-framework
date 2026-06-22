namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class CheckBoxHoverTests
{
    public CheckBoxHoverTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static RecordingDrawingContext PaintIndicator(CheckBox cb)
    {
        var ctx = new RecordingDrawingContext();
        cb.OnPaintContent(ctx, new Rectangle(0, 0, 18, 18));
        return ctx;
    }

    [Fact]
    public void Unchecked_RestFill_IsSurface1()
    {
        var t = ThemeManager.Current;
        var ctx = PaintIndicator(new CheckBox());
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.Surface1));
    }

    [Fact]
    public void Unchecked_HoverFill_DoesNotMatchHeaderSurface2()
    {
        // The DataGrid header is painted with Surface2; a hovered unchecked checkbox must not fill with
        // Surface2 (it would vanish into the header).
        var t = ThemeManager.Current;
        var ctx = PaintIndicator(new CheckBox { IsHovered = true });
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.Surface2));
    }

    [Fact]
    public void Unchecked_HoverFill_IsSurface3()
    {
        var t = ThemeManager.Current;
        var ctx = PaintIndicator(new CheckBox { IsHovered = true });
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.Surface3));
    }

    [Fact]
    public void Unchecked_HoverFill_DiffersFromRestFill()
    {
        var rest = PaintIndicator(new CheckBox());
        var hover = PaintIndicator(new CheckBox { IsHovered = true });
        var restFill = rest.Rects.Find(r => r.Op == "FillRoundedRectWithBorder").Color;
        var hoverFill = hover.Rects.Find(r => r.Op == "FillRoundedRectWithBorder").Color;
        Assert.False(ColorEq(restFill, hoverFill));
    }
}
