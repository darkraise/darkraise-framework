namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The glyph paths are authored on Lucide's 24-unit grid, and <see cref="IconPainter"/> bakes the
/// requested size into the geometry as a scale factor. The stroke has to travel through that same
/// factor: passed straight to the renderer it lands in device pixels, so every icon drawn below 24px
/// — which is nearly all chrome — came out heavier than its own artwork calls for, and the smaller
/// the slot the heavier it read.
/// </summary>
[Collection("ThemeManager")]
public class IconStrokeWeightTests
{
    public IconStrokeWeightTests() => ThemeManager.Initialize();

    private static float ThicknessAt(float size, float? weight = null)
    {
        var ctx = new RecordingDrawingContext();
        if (weight is { } w)
            IconPainter.Stroke(ctx, IconKind.Settings, 0, 0, size, Color.White, w);
        else
            IconPainter.Stroke(ctx, IconKind.Settings, 0, 0, size, Color.White);
        return ctx.Rects.Single(r => r.Op == "StrokePath").Thickness;
    }

    [Theory]
    [InlineData(16f, 1.0f)] // the chrome size: exactly one pixel
    [InlineData(24f, 1.5f)] // the design grid itself: the weight as authored
    [InlineData(32f, 2.0f)]
    public void DefaultStrokeScalesWithTheIconSize(float size, float expected) => Assert.Equal(expected, ThicknessAt(size), 3);

    [Fact]
    public void AnExplicitWeightIsReadOnTheDesignGridToo()
    {
        // A caller asking for 3 asks for three grid units, not three device pixels — so half-size
        // halves it. Without that the parameter would mean something different from the default.
        Assert.Equal(1.5f, ThicknessAt(12f, 3f), 3);
    }

    // ── The other painters ──
    //
    // Several controls carry their own copy of the parse-and-stroke sequence rather than calling
    // IconPainter, and the first pass at this fix reached only three of them: the rail, the menus and
    // the tab strip went on stroking a flat 2px while the buttons beside them had lightened. Each
    // copy therefore gets its own assertion here, because a shared helper is only shared as far as
    // the copies that actually call it.

    private static float ThicknessOfSingleStroke(RecordingDrawingContext ctx) =>
        ctx.Rects.Single(r => r.Op == "StrokePath").Thickness;

    [Fact]
    public void TheIconControlScalesItsStrokeToo()
    {
        // The rail, the title bar and every dialog draw through this control, not through IconPainter.
        var icon = new Icon { Kind = IconKind.Settings, IconSize = 16f };
        icon.IsVisualNode = true;
        var size = icon.Measure(new Size(200, 200));
        icon.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(icon, ctx, icon.Width, icon.Height);

        Assert.Equal(1.0f, ThicknessOfSingleStroke(ctx), 3);
    }

    [Fact]
    public void TheListBoxItemPainterScalesItsStroke()
    {
        var list = new ListBox { Width = 200, Height = 160 };
        list.Items.Add("one");
        list.ItemTemplate = (ctx, itemCtx) => itemCtx.DrawIcon(ctx, IconKind.Check, 0, 0, 16f);

        var recorder = new RecordingDrawingContext();
        list.PaintContentForTest(recorder, new Rectangle(0, 0, 200, 160));

        Assert.Equal(1.0f, ThicknessOfSingleStroke(recorder), 3);
    }
}
