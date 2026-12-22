using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The uniform tile layout at the fewest tiles: a tile is at most 4096 pixels wide and 4096x2304 in area. The dav1d and
// libaom round trips (tools/tests/test_avif_roundtrip.py, the tiles-* cases) check that the tiles decode.
public sealed class TileLayoutTests
{
    [Theory]
    [InlineData(64, 64, 1, 1)]
    [InlineData(4096, 2304, 1, 1)]
    [InlineData(4160, 64, 2, 1)]
    [InlineData(3072, 3136, 1, 2)]
    [InlineData(65536, 65536, 16, 32)]
    public void Tile_counts_follow_the_width_and_area_limits(int width, int height, int cols, int rows)
    {
        TileLayout layout = FrameHeaderWriter.Tiles(FrameHeaderWriter.MiUnits(width), FrameHeaderWriter.MiUnits(height));

        Assert.Equal(cols, layout.Cols);
        Assert.Equal(rows, layout.Rows);
    }

    [Fact]
    public void Starts_are_superblock_aligned_and_end_at_the_frame_edge()
    {
        int miCols = FrameHeaderWriter.MiUnits(4160);
        int miRows = FrameHeaderWriter.MiUnits(3136);

        TileLayout wide = FrameHeaderWriter.Tiles(miCols, FrameHeaderWriter.MiUnits(64));
        TileLayout tall = FrameHeaderWriter.Tiles(FrameHeaderWriter.MiUnits(3072), miRows);

        Assert.Equal([0, 33 * 16, miCols], wide.MiColStarts);
        Assert.Equal([0, 25 * 16, miRows], tall.MiRowStarts);
    }
}
