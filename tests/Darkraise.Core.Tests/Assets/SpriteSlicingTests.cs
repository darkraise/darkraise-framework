using Darkraise.Assets;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Tests.Assets;

public sealed class SpriteSlicingTests
{
    [Fact]
    public void ByCellSize_CutsWholeCellsInReadingOrder()
    {
        IReadOnlyList<RectI> cuts = SpriteSlicing.ByCellSize(64, 32, new SpriteGrid(16, 16));

        Assert.Equal<RectI>(
            [
                new(0, 0, 16, 16),
                new(16, 0, 16, 16),
                new(32, 0, 16, 16),
                new(48, 0, 16, 16),
                new(0, 16, 16, 16),
                new(16, 16, 16, 16),
                new(32, 16, 16, 16),
                new(48, 16, 16, 16),
            ],
            cuts
        );
    }

    [Fact]
    public void ByCellSize_KeepsTheMarginOnEverySide_AndTheSpacingBetweenCells()
    {
        // 2 + 10 + 1 + 10 + 1 + 10 + 2 = 36 across; 3 + 8 + 4 + 8 + 3 = 26 down.
        var grid = new SpriteGrid(10, 8)
        {
            MarginX = 2,
            MarginY = 3,
            SpacingX = 1,
            SpacingY = 4,
        };

        IReadOnlyList<RectI> cuts = SpriteSlicing.ByCellSize(36, 26, grid);

        Assert.Equal<RectI>(
            [new(2, 3, 10, 8), new(13, 3, 10, 8), new(24, 3, 10, 8), new(2, 15, 10, 8), new(13, 15, 10, 8), new(24, 15, 10, 8)],
            cuts
        );
    }

    [Theory]
    [InlineData(35, 26, 2, 2)] // one pixel short of the third column's margin
    [InlineData(36, 25, 3, 1)] // one pixel short of the second row's margin
    [InlineData(9, 26, 0, 0)] // narrower than one cell
    public void ByCellSize_DropsACellThatDoesNotFitWhole(int width, int height, int columns, int rows)
    {
        var grid = new SpriteGrid(10, 8)
        {
            MarginX = 2,
            MarginY = 3,
            SpacingX = 1,
            SpacingY = 4,
        };

        IReadOnlyList<RectI> cuts = SpriteSlicing.ByCellSize(width, height, grid);

        Assert.Equal(columns * rows, cuts.Count);
    }

    [Fact]
    public void ByCellCount_SharesTheSpaceInsideTheMarginsBetweenTheCells()
    {
        // (36 - 2 * 2 - 2 * 1) / 3 = 10 across; (26 - 2 * 3 - 1 * 4) / 2 = 8 down.
        IReadOnlyList<RectI> cuts = SpriteSlicing.ByCellCount(
            36,
            26,
            3,
            2,
            new SpriteGrid(0, 0)
            {
                MarginX = 2,
                MarginY = 3,
                SpacingX = 1,
                SpacingY = 4,
            }
        );

        Assert.Equal<RectI>(
            [new(2, 3, 10, 8), new(13, 3, 10, 8), new(24, 3, 10, 8), new(2, 15, 10, 8), new(13, 15, 10, 8), new(24, 15, 10, 8)],
            cuts
        );
    }

    [Theory]
    [InlineData(65, 33, 4, 2, 8, 16, 16)] // the extra pixel is left over
    [InlineData(4, 4, 5, 1, 0, 0, 0)] // more columns than pixels
    [InlineData(4, 4, 0, 1, 0, 0, 0)]
    public void ByCellCount_FloorsTheCellSize_AndCutsNothingWhenACellWouldBeEmpty(
        int width,
        int height,
        int columns,
        int rows,
        int count,
        int cellWidth,
        int cellHeight
    )
    {
        IReadOnlyList<RectI> cuts = SpriteSlicing.ByCellCount(width, height, columns, rows, new SpriteGrid(0, 0));

        Assert.Equal(count, cuts.Count);
        if (count > 0)
            Assert.Equal((cellWidth, cellHeight), (cuts[^1].Width, cuts[^1].Height));
    }

    [Fact]
    public void ByGaps_BoundsEachOpaqueRegion_JoiningDiagonalNeighbours_InRowsThenLeftToRight()
    {
        using PixelBuffer sheet = Sheet(
            20,
            12,
            [
                new(12, 1, 3, 4), // right of the first row, its top a little lower
                new(1, 0, 4, 4), // left of the first row
                new(2, 7, 2, 2), // second row: two squares touching at a corner are one region
                new(4, 9, 2, 2),
            ]
        );

        IReadOnlyList<RectI> cuts = SpriteSlicing.ByGaps(sheet, minimumSize: 1);

        Assert.Equal<RectI>([new(1, 0, 4, 4), new(12, 1, 3, 4), new(2, 7, 4, 4)], cuts);
    }

    [Fact]
    public void ByGaps_MergesRegionsWhoseBoundsOverlap_AndDropsThoseUnderTheMinimumSize()
    {
        using PixelBuffer sheet = Sheet(
            20,
            10,
            [
                // A ring with a dot inside it: two regions, one sprite.
                new(0, 0, 7, 1),
                new(0, 6, 7, 1),
                new(0, 0, 1, 7),
                new(6, 0, 1, 7),
                new(3, 3, 1, 1),
                // A speck smaller than the minimum on either side.
                new(15, 2, 2, 1),
            ]
        );

        IReadOnlyList<RectI> cuts = SpriteSlicing.ByGaps(sheet, minimumSize: 3);

        Assert.Equal<RectI>([new(0, 0, 7, 7)], cuts);
    }

    [Fact]
    public void ByGaps_FindsEverySpriteOfALargeSheet_InReadingOrder()
    {
        const int Side = 2048;
        const int Cell = 16;
        var squares = new List<RectI>();
        for (int y = 0; y < Side; y += Cell)
        for (int x = 0; x < Side; x += Cell)
            squares.Add(new RectI(x + 4, y + 4, 8, 8));
        using PixelBuffer sheet = Sheet(Side, Side, [.. squares]);

        IReadOnlyList<RectI> cuts = SpriteSlicing.ByGaps(sheet, minimumSize: 1);

        Assert.Equal<RectI>(squares, cuts);
    }

    [Fact]
    public void ByGaps_ReadsAlphaOnly_SoAFullyTransparentSheetHasNoCuts()
    {
        using var sheet = PixelBuffer.Allocate(4, 4, PixelFormat.Rgba8);
        for (int y = 0; y < 4; y++)
            sheet.GetRow(0, y).Fill(200);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
            sheet.GetRow(0, y)[(x * 4) + 3] = 0;

        Assert.Empty(SpriteSlicing.ByGaps(sheet, minimumSize: 1));
    }

    [Fact]
    public void ByGaps_RefusesAFormatWithoutEightBitAlpha()
    {
        using var sheet = PixelBuffer.Allocate(2, 2, PixelFormat.Rgb8);

        Assert.Throws<ArgumentException>(() => SpriteSlicing.ByGaps(sheet, minimumSize: 1));
    }

    [Fact]
    public void SkipEmpty_DropsCutsWithNoOpaquePixel()
    {
        using PixelBuffer sheet = Sheet(32, 16, [new(20, 3, 1, 1)]);
        IReadOnlyList<RectI> cells = SpriteSlicing.ByCellSize(32, 16, new SpriteGrid(16, 16));

        Assert.Equal<RectI>([new(16, 0, 16, 16)], SpriteSlicing.SkipEmpty(sheet, cells));
    }

    [Theory]
    [InlineData(0, 1, "hero_0.png")]
    [InlineData(5, 10, "hero_5.png")]
    [InlineData(5, 11, "hero_05.png")]
    [InlineData(10, 11, "hero_10.png")]
    [InlineData(7, 1000, "hero_007.png")]
    public void SliceFileName_NumbersFromZero_PaddedToTheLastNumbersDigits(int index, int count, string expected) =>
        Assert.Equal(expected, SpriteSlicing.SliceFileName("hero", index, count));

    /// <summary>A transparent sheet with opaque white rectangles.</summary>
    private static PixelBuffer Sheet(int width, int height, RectI[] opaque)
    {
        var sheet = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
            sheet.GetRow(0, y).Clear();
        foreach (RectI rect in opaque)
        {
            for (int y = rect.Y; y < rect.Y + rect.Height; y++)
                sheet.GetRow(0, y).Slice(rect.X * 4, rect.Width * 4).Fill(255);
        }

        return sheet;
    }
}
