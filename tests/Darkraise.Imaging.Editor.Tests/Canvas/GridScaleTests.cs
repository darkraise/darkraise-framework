using Darkraise.Imaging.Editor.Canvas;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// The grid's pitch (FR-UI-09). Drawn in DOCUMENT pixels, so it scrolls and zooms with the picture
/// rather than sitting on the glass — a grid fixed to the screen would be a texture and not a measure.
/// </summary>
public sealed class GridScaleTests
{
    [Fact]
    public void CellEdgesLandOnTheSpacingAndSubdivisionsDivideThem()
    {
        var lines = GridScale
            .Lines(0, 200, scale: 1.0, spacingDocumentPx: 20, subdivisions: 4)
            .ToList();

        Assert.Equal(
            [0.0, 20.0, 40.0, 60.0, 80.0, 100.0, 120.0, 140.0, 160.0, 180.0, 200.0],
            lines.Where(l => l.IsMajor).Select(l => l.DocumentPosition)
        );
        // Four subdivisions of a twenty-pixel cell is a line every five, the document origin included.
        Assert.Equal(0.0, lines[0].DocumentPosition, 6);
        Assert.Equal(5.0, lines[1].DocumentPosition, 6);
        Assert.False(lines[1].IsMajor);
        Assert.Equal(41, lines.Count);
    }

    /// <summary>
    /// The grid is anchored to the DOCUMENT's origin, not to wherever the view starts, so scrolling
    /// slides the picture and the grid together instead of dragging the grid along with the viewport.
    /// </summary>
    [Fact]
    public void TheGridStaysPutUnderAScrolledView()
    {
        var lines = GridScale
            .Lines(37, 200, scale: 1.0, spacingDocumentPx: 20, subdivisions: 1)
            .ToList();

        // The span runs 37..237, so the first line is the next multiple of twenty past the edge and the
        // last is the final one inside it — neither is anchored to where the view starts.
        Assert.Equal(
            [40.0, 60.0, 80.0, 100.0, 120.0, 140.0, 160.0, 180.0, 200.0, 220.0],
            lines.Select(l => l.DocumentPosition)
        );
    }

    /// <summary>
    /// Zoomed out far enough, the subdivisions would be a line every two pixels and the picture would
    /// disappear under a wash that gets more solid the further out a person goes. The subdivisions drop
    /// out first and the cell edges stay, which is the rank that still means something.
    /// </summary>
    [Fact]
    public void SubdivisionsDropOutBeforeTheCellEdgesDo()
    {
        // 20 px cells at 25%: cells are 5 px apart on screen, subdivisions would be 1.25.
        var lines = GridScale
            .Lines(0, 400, scale: 0.25, spacingDocumentPx: 20, subdivisions: 4)
            .ToList();

        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.True(l.IsMajor));
    }

    /// <summary>
    /// And when even the cell edges are closer than the floor, the grid stops drawing rather than
    /// filling the canvas with ink. A grid that never gives up is worse than no grid at all.
    /// </summary>
    [Fact]
    public void TheGridGivesUpRatherThanFillingTheCanvas()
    {
        Assert.Empty(GridScale.Lines(0, 4000, scale: 0.1, spacingDocumentPx: 20, subdivisions: 4));
    }

    /// <summary>
    /// Zoomed in, both ranks are comfortably apart and every one of them is drawn — the grid refines as
    /// the view does, which is the other half of what makes it usable at any zoom.
    /// </summary>
    [Fact]
    public void EverythingIsDrawnWhenTheViewIsZoomedIn()
    {
        var lines = GridScale
            .Lines(0, 800, scale: 8.0, spacingDocumentPx: 20, subdivisions: 4)
            .ToList();

        Assert.Contains(lines, l => !l.IsMajor);
        Assert.Contains(lines, l => l.IsMajor);
    }

    [Theory]
    [InlineData(0.0, 400.0, 20, 4)]
    [InlineData(1.0, 0.0, 20, 4)]
    [InlineData(1.0, 400.0, 0, 4)]
    [InlineData(1.0, 400.0, 20, 0)]
    public void ADegenerateGridYieldsNothingRatherThanSpinning(
        double scale,
        double length,
        int spacing,
        int subdivisions
    )
    {
        Assert.Empty(GridScale.Lines(0, length, scale, spacing, subdivisions));
    }
}
