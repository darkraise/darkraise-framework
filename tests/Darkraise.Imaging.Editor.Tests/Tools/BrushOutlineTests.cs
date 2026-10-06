using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public class BrushOutlineTests
{
    private static BrushToolController Hovering(double size, PointD? at)
    {
        var tool = new BrushToolController(
            ToolId.Brush,
            BrushToolKind.Brush,
            new BrushOptionsViewModel { Size = size }
        );
        tool.Activate(ToolContextTests.EmptyContext());
        if (at is { } point)
            tool.PointerMove(
                new CanvasPointerEvent(point, point, PointerButton.None, KeyModifiers.None, 0)
            );
        return tool;
    }

    [Fact]
    public void ThereIsNoOutlineBeforeThePointerEntersTheCanvas()
    {
        var tool = Hovering(size: 40, at: null);

        Assert.Null(tool.OutlineFor(new CanvasViewState(1.0, new PointD(0, 0)), dpiScale: 1.0));
    }

    [Fact]
    public void TheOutlineIsAtTheHoverPointInDips()
    {
        var tool = Hovering(size: 40, at: new PointD(50, 50));

        var outline = Assert.NotNull(
            tool.OutlineFor(new CanvasViewState(1.0, new PointD(0, 0)), dpiScale: 1.0)
        );
        Assert.Equal(50.0, outline.Center.X, precision: 3);
        Assert.Equal(50.0, outline.Center.Y, precision: 3);
        Assert.Equal(20.0, outline.RadiusPx, precision: 3);
    }

    [Fact]
    public void TheOutlineTracksTheDocumentOriginUnderAPan()
    {
        var tool = Hovering(size: 40, at: new PointD(50, 50));

        // A document origin of (10,20) means the hover point at document (50,50) sits 40,30 screen
        // pixels from the canvas's own top-left — the pan has to be reflected in Center, not just in
        // whether the outline exists at all.
        var outline = Assert.NotNull(
            tool.OutlineFor(new CanvasViewState(1.0, new PointD(10, 20)), dpiScale: 1.0)
        );
        Assert.Equal(40.0, outline.Center.X, precision: 3);
        Assert.Equal(30.0, outline.Center.Y, precision: 3);
    }

    [Fact]
    public void TheOutlineGrowsWithZoomSoItShowsTheTrueFootprint()
    {
        var tool = Hovering(size: 40, at: new PointD(50, 50));

        var outline = Assert.NotNull(
            tool.OutlineFor(new CanvasViewState(2.0, new PointD(0, 0)), dpiScale: 1.0)
        );
        // The centre scales with zoom exactly as the radius does — an implementation that scaled only
        // the radius while leaving Center at the raw document point would still pass a radius-only
        // assertion here, which is why both are pinned.
        Assert.Equal(100.0, outline.Center.X, precision: 3);
        Assert.Equal(100.0, outline.Center.Y, precision: 3);
        Assert.Equal(40.0, outline.RadiusPx, precision: 3);
    }

    [Fact]
    public void TheOutlineConvertsPhysicalPixelsToDipsAtNonUnitDpi()
    {
        var tool = Hovering(size: 40, at: new PointD(50, 50));

        // CanvasViewState.DocumentToScreen and the brush size/scale product are both PHYSICAL device
        // pixels; the drawing context this feeds draws in DIPs. An implementation that forgot the DPI
        // division would return exactly (50,50)/20 here instead — the same numbers the dpiScale:1.0
        // facts above assert — so this is the one fact that actually exercises the conversion.
        var outline = Assert.NotNull(
            tool.OutlineFor(new CanvasViewState(1.0, new PointD(0, 0)), dpiScale: 1.5)
        );
        Assert.Equal(50.0 / 1.5, outline.Center.X, precision: 3);
        Assert.Equal(50.0 / 1.5, outline.Center.Y, precision: 3);
        Assert.Equal(20.0 / 1.5, outline.RadiusPx, precision: 3);
    }

    [Fact]
    public void AnOutlineTooSmallToSeeIsClampedRatherThanVanishing()
    {
        var tool = Hovering(size: 1, at: new PointD(50, 50));

        var outline = Assert.NotNull(
            tool.OutlineFor(new CanvasViewState(0.02, new PointD(0, 0)), dpiScale: 1.0)
        );
        // Against a literal, not BrushToolController.MinOutlineRadiusPx: asserting against the same
        // constant the implementation clamps to cannot detect the floor itself being lowered to zero.
        Assert.True(outline.RadiusPx >= 3.0);
    }

    [Fact]
    public void ThePointerLeavingTheCanvasClearsTheOutline()
    {
        var tool = Hovering(size: 40, at: new PointD(50, 50));
        Assert.NotNull(tool.OutlineFor(new CanvasViewState(1.0, new PointD(0, 0)), dpiScale: 1.0));

        tool.PointerLeave();

        Assert.Null(tool.OutlineFor(new CanvasViewState(1.0, new PointD(0, 0)), dpiScale: 1.0));
    }

    [Fact]
    public void TheBrushReportsThatItPaintsAnOverlay()
    {
        var tool = Hovering(size: 40, at: null);

        // CanvasControl gates its per-pointer-move repaint on this, so a false here would silently
        // freeze the outline in place.
        Assert.True(tool.PaintsOverlay);
    }
}
