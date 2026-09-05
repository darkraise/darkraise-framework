using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// An icon painted under an ancestor scale (a GraphNodeHost at zoom, a Viewbox) must land where the
/// scaled layout puts it. Translate post-multiplies in world space, so a raw local offset escapes the
/// scale and the glyph drifts towards the far corner of its slot as the zoom drops.
/// </summary>
[Collection("ThemeManager")]
public class IconZoomTransformTests
{
    public IconZoomTransformTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext.RecordedRect PaintIcon(float scale)
    {
        var icon = new Icon { Kind = IconKind.Info, IconSize = 24 };
        icon.ArrangeOverride(new Rectangle(0, 0, 72, 72));
        var ctx = new RecordingDrawingContext();
        ctx.Scale(scale, scale);
        icon.OnPaintContent(ctx, new Rectangle(0, 0, 72, 72));
        return Assert.Single(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Icon_UnderAncestorScale_StaysCentredInItsSlot()
    {
        var full = PaintIcon(1f);
        var half = PaintIcon(0.5f);

        Assert.Equal(full.X * 0.5f, half.X, 2);
        Assert.Equal(full.Y * 0.5f, half.Y, 2);
        Assert.Equal(full.W * 0.5f, half.W, 2);
    }

    private static RecordingDrawingContext.RecordedRect PaintStroked(float scale)
    {
        var ctx = new RecordingDrawingContext();
        ctx.Scale(scale, scale);
        IconPainter.Stroke(ctx, IconKind.Info, 24f, 24f, 24f, ThemeManager.Current.Foreground);
        return Assert.Single(ctx.Rects, r => r.Op == "StrokePath");
    }

    private static RecordingDrawingContext.RecordedRect PaintFilled(float scale)
    {
        var ctx = new RecordingDrawingContext();
        ctx.Scale(scale, scale);
        IconPainter.Fill(ctx, IconKind.Info, 24f, 24f, 24f, ThemeManager.Current.Foreground);
        return Assert.Single(ctx.Rects, r => r.Op == "FillPath");
    }

    [Fact]
    public void IconPainter_Stroke_UnderAncestorScale_StaysAtItsOffset()
    {
        var full = PaintStroked(1f);
        var half = PaintStroked(0.5f);

        Assert.Equal(full.X * 0.5f, half.X, 2);
        Assert.Equal(full.Y * 0.5f, half.Y, 2);
    }

    [Fact]
    public void IconPainter_Fill_UnderAncestorScale_StaysAtItsOffset()
    {
        var full = PaintFilled(1f);
        var half = PaintFilled(0.5f);

        Assert.Equal(full.X * 0.5f, half.X, 2);
        Assert.Equal(full.Y * 0.5f, half.Y, 2);
    }
}
