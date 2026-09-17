namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBackgroundTests
{
    public NodeGraphBackgroundTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph
        {
            Width = w,
            Height = h,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void BackgroundDefaultsToNoneAndPaintsNothing()
    {
        var graph = Canvas();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.BackgroundDrawCountForTests);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void DotTilePeriodMatchesTheFractionalGridAndDrawingTransform(float contextScale)
    {
        using var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(15, 15);
        graph.SetViewport(new GraphViewport(7, 13, 0.75f));
        var ctx = new RecordingDrawingContext();
        ctx.Scale(contextScale, contextScale);
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        var tiles = ctx.Images.Where(item => item.Op == "DrawImageData").ToList();
        Assert.NotEmpty(tiles);
        float cell = 15 * 0.75f * contextScale;
        float cellsPerTile = tiles[0].DestW / cell;
        Assert.Equal(MathF.Round(cellsPerTile), cellsPerTile, 0.001f);
        foreach (var tile in tiles)
        {
            float firstDot = tile.DestX + cell / 2;
            // Graph pan is composed after the scale, in the drawing context's world coordinates.
            float gridIndex = (firstDot - graph.Viewport.X) / cell;
            Assert.Equal(MathF.Round(gridIndex), gridIndex, 0.001f);
        }
    }

    [Fact]
    public void BackgroundSpacingCanUseFractionalDisplayCoordinatesWithoutEnablingSnap()
    {
        using var graph = Canvas(100, 100);
        graph.Options.Chrome.Background = GraphBackground.Lines;
        graph.Options.Chrome.GridSpacing = new GraphPoint(12.5f, 17.5f);
        int invalidations = graph.BackgroundInvalidateCountForTests;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 100, 100);
        Assert.Equal(9 + 6, graph.BackgroundDrawCountForTests);
        Assert.False(graph.Options.Viewport.SnapToGrid);
        graph.Options.Chrome.GridSpacing = new GraphPoint(15.5f, 17.5f);
        Assert.True(graph.BackgroundInvalidateCountForTests > invalidations);
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.Options.Chrome.GridSpacing = new GraphPoint(0, 20));
    }

    [Fact]
    public void VeryLargeGridDoesNotAllocateABitmapForTheEmptySpaceBetweenDots()
    {
        using var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Chrome.GridSpacing = new GraphPoint(100000, 100000);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, graph.Width, graph.Height);
        Assert.Empty(ctx.Images);
        Assert.Contains(ctx.Rects, rect => rect.Op == "FillEllipse");
    }

    /// <summary>
    /// The pattern reaches the device as a handful of tile blits, not as one draw per dot. One
    /// ellipse per dot ran to tens of thousands of calls a frame just above the legibility cutoff,
    /// which is what made pan and zoom crawl; the dot count below is the pattern, the blit count is
    /// the cost.
    /// </summary>
    [Fact]
    public void DotsReachTheDeviceAsTilesNotAsOneDrawPerDot()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(20, 20);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(41 * 31, graph.BackgroundDrawCountForTests);
        Assert.InRange(graph.BackgroundBlitCountForTests, 1, 64);
    }

    /// <summary>A pan inside one cell reuses the tile; only the blit origin moves.</summary>
    [Fact]
    public void PanningDoesNotRebuildTheTile()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(20, 20);
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        int before = graph.BackgroundBlitCountForTests;

        graph.Viewport = new GraphViewport(7f, 3f, 1f);
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.InRange(graph.BackgroundBlitCountForTests, before - 1, before + 1);
    }

    /// <summary>
    /// The zoom band the tiling exists for. At a gap that survives the legibility cutoff but spreads
    /// the pattern across a wide board, the dot count runs to tens of thousands and the blit count
    /// must not follow it.
    /// </summary>
    [Fact]
    public void ADenseZoomedOutPatternStaysCheap()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(20, 20);
        graph.Viewport = new GraphViewport(0f, 0f, 0.3f);

        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.True(graph.BackgroundDrawCountForTests > 10_000);
        Assert.InRange(graph.BackgroundBlitCountForTests, 1, 200);
    }

    /// <summary>Nothing to paint, nothing blitted — the legibility cutoff still short-circuits.
    /// Expressed through the gap rather than the zoom, because the viewport clamps zoom to the
    /// configured range and would not accept one low enough.</summary>
    [Fact]
    public void BelowTheLegibilityFloorNothingIsBlitted()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(2, 2);

        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(0, graph.BackgroundDrawCountForTests);
        Assert.Equal(0, graph.BackgroundBlitCountForTests);
    }

    [Fact]
    public void DotsPaintOnAGridAcrossTheVisibleArea()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(100, 100); // 800x600 canvas at zoom 1 => 9 x 7 = 63 dots
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(63, graph.BackgroundDrawCountForTests);
    }

    /// <summary>
    /// The bound is the whole point: at low zoom an unbounded loop draws tens of thousands of dots
    /// per frame. Below 4 logical units of on-screen gap the pattern is illegible anyway.
    /// </summary>
    [Fact]
    public void DotsStopPaintingOnceTheOnScreenGapIsIllegible()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(10, 10);
        graph.SetZoomRange(0.05f, 4f);
        graph.SetViewport(new GraphViewport(0f, 0f, 0.3f)); // 10 * 0.3 = 3 < 4
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.BackgroundDrawCountForTests);
    }

    [Fact]
    public void DotsAreSpacedByTheSnapGrid()
    {
        var graph = Canvas();
        graph.Options.Viewport.SnapGrid = new Size(40, 40);
        graph.Options.Chrome.Background = GraphBackground.Dots;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        // 800/40 + 1 = 21 columns, 600/40 + 1 = 16 rows
        Assert.Equal(21 * 16, graph.BackgroundDrawCountForTests);
    }

    /// <summary>
    /// Reaching the final assertion at all is the regression check. The old loop accumulated
    /// `x += gap` in floating point; once the starting coordinate's magnitude pushed gap below its
    /// own ULP, that addition became a no-op and the outer loop never advanced or terminated. An
    /// extreme pan (viewport.X far from the origin) with a small gap reproduces that magnitude.
    /// </summary>
    [Fact]
    public void PaintingTerminatesAtAnExtremePan()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(4, 4);
        graph.SetViewport(new GraphViewport(-100_000_000f, 0f, 1f));
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        // The legibility guard already implies a ceiling of roughly Width/MinOnScreenGap columns
        // and Height/MinOnScreenGap rows (201 x 151 for an 800x600 canvas with the 4-unit floor),
        // so the draw count must fall within that bound regardless of how far the pan shifted the
        // starting coordinate.
        const int maxColumns = 201; // ceil(800 / 4) + 1
        const int maxRows = 151; // ceil(600 / 4) + 1
        Assert.InRange(graph.BackgroundDrawCountForTests, 0, maxColumns * maxRows);
    }

    [Fact]
    public void ChangingTheSnapGridInvalidatesTheBackdrop()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        int before = graph.BackgroundInvalidateCountForTests;

        graph.Options.Viewport.SnapGrid = new Size(50, 50);

        Assert.True(graph.BackgroundInvalidateCountForTests > before);
    }

    [Fact]
    public void LinesPaintOneStrokePerRowAndColumn()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Lines;
        graph.Options.Viewport.SnapGrid = new Size(100, 100);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(9 + 7, graph.BackgroundDrawCountForTests);
    }

    [Fact]
    public void CrossPaintsTwoTicksPerIntersection()
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Cross;
        graph.Options.Viewport.SnapGrid = new Size(100, 100);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(63 * 2, graph.BackgroundDrawCountForTests);
    }

    [Fact]
    public void EveryVariantRespectsTheLegibilityBound()
    {
        foreach (var variant in new[] { GraphBackground.Dots, GraphBackground.Lines, GraphBackground.Cross })
        {
            var graph = Canvas();
            graph.Options.Chrome.Background = variant;
            graph.Options.Viewport.SnapGrid = new Size(10, 10);
            graph.SetZoomRange(0.05f, 4f);
            graph.SetViewport(new GraphViewport(0f, 0f, 0.3f));
            var ctx = new RecordingDrawingContext();

            VisualTreeRenderer.Render(graph, ctx, 800, 600);

            Assert.Equal(0, graph.BackgroundDrawCountForTests);
        }
    }

    /// <summary>
    /// The tiles are blitted in device space, so their bounds must be the canvas's device-space
    /// corners, not its logical size. A canvas mounted anywhere but the window origin (or shown on a
    /// scaled display) otherwise loses the pattern past its logical width, measured from the wrong
    /// edge.
    /// </summary>
    [Fact]
    public void DotTilesCoverACanvasMountedAwayFromTheWindowOrigin()
    {
        const float originX = 300f;
        const float originY = 100f;
        var graph = Canvas(400, 300);
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(20, 20);

        var ctx = new RecordingDrawingContext();
        ctx.Translate(originX, originY);
        VisualTreeRenderer.Render(graph, ctx, 400, 300);

        var tiles = ctx.Images.Where(i => i.Op == "DrawImageData").ToList();
        Assert.NotEmpty(tiles);
        float tileWidth = tiles[0].DestW;
        float tileHeight = tiles[0].DestH;

        Assert.True(tiles.Max(t => t.DestX + t.DestW) >= originX + 400, "the pattern stops short of the canvas's right edge");
        Assert.True(tiles.Max(t => t.DestY + t.DestH) >= originY + 300, "the pattern stops short of the canvas's bottom edge");
        Assert.True(tiles.Min(t => t.DestX) > originX - tileWidth, "tiles are blitted left of the canvas");
        Assert.True(tiles.Min(t => t.DestY) > originY - tileHeight, "tiles are blitted above the canvas");
    }

    /// <summary>At a render scale above 1 the tile carries that many pixels per DIP, so dots stay crisp
    /// instead of a 96-DPI raster being stretched.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2.16f)]
    public void DotTileCarriesPixelScalePixelsPerDip(float pixelScale)
    {
        var graph = Canvas();
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Viewport.SnapGrid = new Size(20, 20);
        var ctx = new RecordingDrawingContext { PixelScale = pixelScale };

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var tile = ctx.Images.First(i => i.Op == "DrawImageData");
        Assert.InRange(tile.PixelWidth / tile.DestW, pixelScale * 0.95f, pixelScale * 1.05f);
    }
}
