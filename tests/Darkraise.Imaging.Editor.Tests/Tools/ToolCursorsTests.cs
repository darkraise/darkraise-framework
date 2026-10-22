using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;
using PointF = System.Drawing.PointF;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolCursorsTests
{
    [Theory]
    [InlineData(SelectionCombineMode.Replace, IconKind.None)]
    [InlineData(SelectionCombineMode.Add, IconKind.Plus)]
    [InlineData(SelectionCombineMode.Subtract, IconKind.Minus)]
    [InlineData(SelectionCombineMode.Intersect, IconKind.X)]
    public void ASelectionModeBadgesTheCursor(SelectionCombineMode mode, IconKind badge)
    {
        var cursor = ToolCursors.ForSelection(ToolCursors.Lasso, mode);

        Assert.Equal(ToolCursors.Lasso.Glyph, cursor.Glyph);
        Assert.Equal(ToolCursors.Lasso.Hotspot, cursor.Hotspot);
        Assert.Equal(badge == IconKind.None ? null : CursorGlyph.Icon(badge), cursor.Badge);
    }

    [Fact]
    public void TipFor_GivesEachPaintingToolItsGlyph()
    {
        Assert.Equal(ToolCursors.BrushTip, ToolCursors.TipFor(ToolId.Brush));
        Assert.Equal(ToolCursors.PencilTip, ToolCursors.TipFor(ToolId.Pencil));
        Assert.Equal(ToolCursors.EraserTip, ToolCursors.TipFor(ToolId.Eraser));
        Assert.Equal(ToolCursors.CloneTip, ToolCursors.TipFor(ToolId.Clone));
        Assert.Equal(ToolCursors.HealTip, ToolCursors.TipFor(ToolId.HealingBrush));
        Assert.Equal(ToolCursors.HealTip, ToolCursors.TipFor(ToolId.SpotHeal));
    }

    [Fact]
    public void TheHotspotsAreTheSpecTablesWorkingPoints()
    {
        Assert.Equal(new PointF(4, 4.7f), ToolCursors.Move.Hotspot);
        Assert.Equal(new PointF(7, 22), ToolCursors.Lasso.Hotspot);
        Assert.Equal(new PointF(5, 19), ToolCursors.PolygonLasso.Hotspot);
        Assert.Equal(new PointF(15, 9), ToolCursors.Wand.Hotspot);
        Assert.Equal(new PointF(6, 6), ToolCursors.Crop.Hotspot);
        Assert.Equal(new PointF(20, 22), ToolCursors.PaintBucket.Hotspot);
        Assert.Equal(new PointF(2, 22), ToolCursors.Eyedropper.Hotspot);
        Assert.Equal(new PointF(11, 11), ToolCursors.ZoomIn.Hotspot);
        Assert.Equal(new PointF(12, 12), ToolCursors.Cross.Hotspot);
        Assert.Equal(new PointF(12, 21), ToolCursors.CloneTip.Hotspot);
    }

    [Fact]
    public void TheCrossIsThePreciseCrossGlyph()
    {
        Assert.Same(EditorGlyphs.PreciseCross, ToolCursors.Cross.Glyph.Painter);
        Assert.Same(EditorGlyphs.CloneStamp, ToolCursors.CloneTip.Glyph.Painter);
        Assert.Same(EditorGlyphs.Healing, ToolCursors.HealTip.Glyph.Painter);
    }

    [Fact]
    public void AllHoldsEveryDescriptionOnce_OnTheIconGrid()
    {
        Assert.Equal(31, ToolCursors.All.Count);
        Assert.Equal(ToolCursors.All.Count, ToolCursors.All.Distinct().Count());
        Assert.All(ToolCursors.All, c => Assert.InRange(c.Hotspot.X, 0f, 24f));
        Assert.All(ToolCursors.All, c => Assert.InRange(c.Hotspot.Y, 0f, 24f));
    }
}
