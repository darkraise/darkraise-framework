using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class PaintingToolCursorTests
{
    // At scale 1 a 20 px tip has a 10 DIP radius; at scale 0.1 it has 1 DIP, below the 3 DIP minimum.
    private static readonly CanvasViewState Near = new(1.0, new PointD(0, 0));
    private static readonly CanvasViewState Far = new(0.1, new PointD(0, 0));

    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.None, KeyModifiers.None, 0);

    [Theory]
    [InlineData(ToolId.Brush, BrushToolKind.Brush)]
    [InlineData(ToolId.Pencil, BrushToolKind.Pencil)]
    [InlineData(ToolId.Eraser, BrushToolKind.Eraser)]
    public void ABrushTool_ShowsTheCrossWithItsOutline_AndItsGlyphWhenClamped(ToolId id, BrushToolKind kind)
    {
        var tool = new BrushToolController(id, kind, new BrushOptionsViewModel(id) { Size = 20 });
        tool.PointerMove(At(50, 50));

        Assert.False(tool.IsTipClamped(Near, 1.0));
        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.None, Near, 1.0));
        Assert.True(tool.IsTipClamped(Far, 1.0));
        Assert.Equal(ToolCursors.TipFor(id), tool.CursorFor(KeyModifiers.None, Far, 1.0));
    }

    [Theory]
    [InlineData(KeyModifiers.Shift)]
    [InlineData(KeyModifiers.Alt)]
    [InlineData(KeyModifiers.Shift | KeyModifiers.Alt)]
    public void ABrushToolsCursor_IgnoresModifiers(KeyModifiers held)
    {
        var tool = new BrushToolController(ToolId.Brush, BrushToolKind.Brush, new BrushOptionsViewModel { Size = 20 });

        Assert.Equal(ToolCursors.Cross, tool.CursorFor(held, Near, 1.0));
        Assert.Equal(ToolCursors.BrushTip, tool.CursorFor(held, Far, 1.0));
    }

    [Fact]
    public void AClampedBrush_DrawsNoOutline()
    {
        var tool = new BrushToolController(ToolId.Brush, BrushToolKind.Brush, new BrushOptionsViewModel { Size = 20 });
        tool.PointerMove(At(50, 50));
        var near = new RecordingDrawingContext();
        var far = new RecordingDrawingContext();

        tool.PaintOverlay(near, Near, 1.0);
        tool.PaintOverlay(far, Far, 1.0);

        Assert.Single(near.Calls.OfType<RecordingDrawingContext.Ellipse>());
        Assert.Empty(far.Calls.OfType<RecordingDrawingContext.Ellipse>());
    }

    [Fact]
    public void SpotHeal_DecidesOnItsHealRadius()
    {
        var tool = new SpotHealToolController(ToolId.SpotHeal, new SpotHealOptionsViewModel { Size = 40 });

        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.None, Near, 1.0));
        Assert.Equal(ToolCursors.HealTip, tool.CursorFor(KeyModifiers.None, new CanvasViewState(0.01, new PointD(0, 0)), 1.0));
    }

    [Theory]
    [InlineData(ToolId.Clone, BrushToolKind.CloneStamp)]
    [InlineData(ToolId.HealingBrush, BrushToolKind.HealingBrush)]
    public void ASourceTool_ShowsTheSourcePickerWhileAltIsHeld(ToolId id, BrushToolKind kind)
    {
        var tool = new CloneToolController(id, new CloneOptionsViewModel(id) { Size = 20 }, kind: kind);

        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.None, Near, 1.0));
        Assert.Equal(ToolCursors.SourcePick, tool.CursorFor(KeyModifiers.Alt, Near, 1.0));
        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.Shift, Near, 1.0));
        Assert.Equal(ToolCursors.SourcePick, tool.CursorFor(KeyModifiers.Shift | KeyModifiers.Alt, Near, 1.0));
        Assert.Equal(ToolCursors.TipFor(id), tool.CursorFor(KeyModifiers.None, Far, 1.0));
    }

    [Fact]
    public void Clone_TracksAndDrawsItsTipOutline()
    {
        var tool = new CloneToolController(ToolId.Clone, new CloneOptionsViewModel { Size = 20 });

        Assert.Null(tool.OutlineFor(Near, 1.0));
        tool.PointerMove(At(50, 50));
        var outline = tool.OutlineFor(Near, 1.0);
        Assert.NotNull(outline);
        Assert.Equal(new PointD(50, 50), outline.Value.Center);
        Assert.Equal(10.0, outline.Value.RadiusPx);

        var dc = new RecordingDrawingContext();
        tool.PaintOverlay(dc, Near, 1.0);
        Assert.Single(dc.Calls.OfType<RecordingDrawingContext.Ellipse>());

        tool.PointerLeave();
        Assert.Null(tool.OutlineFor(Near, 1.0));
    }
}
