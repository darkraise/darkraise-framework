using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class TileRasterSinkOrientationTests
{
    // 300 x 520 crosses a tile column and two tile rows, so both the whole-band fast path and the
    // partial last band are exercised.
    private const int Width = 300;
    private const int Height = 520;

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(6, true)]
    [InlineData(8, false)]
    public async Task Sink_BakesOrientation_LikeWriteBandOriented(int orientation, bool wholeImage)
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        byte[] source = Pattern();
        int stride = Width * 4;

        DecodedImage viaSink;
        TileDeltaSet sinkDelta;
        using (var sink = new TileRasterSink(engine.Store))
        {
            sink.Begin(new SizeI(Width, Height), TileFormat.Bgra8, orientation);
            // Whole image in one call: two aligned bands take the fast path, then the last 8 rows.
            // Uneven chunks: the sink must regroup them into 256-row bands before baking.
            int y = 0;
            foreach (int rows in wholeImage ? new[] { Height } : new[] { 100, 300, 120 })
            {
                sink.WriteRows(y, rows, source.AsSpan(y * stride, rows * stride), stride);
                y += rows;
            }
            viaSink = sink.Complete(out sinkDelta);
        }

        var (transpose, flipX, flipY) = SurfaceIngest.OrientationTransform(orientation);
        var destSize = transpose ? new SizeI(Height, Width) : new SizeI(Width, Height);
        var expected = TileSurface.CreateUniform(destSize, TileFormat.Bgra8, 0ul, engine.Store);
        using var writer = new SurfaceWriter(expected, engine.Store);
        for (int band = 0; band < Height; band += TileFormat.TileSize)
        {
            int rows = Math.Min(TileFormat.TileSize, Height - band);
            SurfaceIngest.WriteBandOriented(
                writer,
                source.AsSpan(band * stride, rows * stride),
                band,
                rows,
                stride,
                TileFormat.Bgra8,
                destSize,
                transpose,
                flipX,
                flipY
            );
        }
        var reference = writer.Complete(out var referenceDelta);

        try
        {
            Assert.Equal(orientation, viaSink.ExifOrientation);
            Assert.Equal(destSize, viaSink.Surface.Size);
            for (int ty = 0; ty < reference.TilesY; ty++)
            for (int tx = 0; tx < reference.TilesX; tx++)
            {
                using var a = viaSink.Surface.ReadTile(new TileIndex(tx, ty));
                using var b = reference.ReadTile(new TileIndex(tx, ty));
                Assert.True(a.Pixels.SequenceEqual(b.Pixels), $"tile ({tx},{ty}) differs for orientation {orientation}");
            }
        }
        finally
        {
            sinkDelta.ReleaseAfters();
            sinkDelta.Dispose();
            referenceDelta.ReleaseAfters();
            referenceDelta.Dispose();
        }
    }

    private static byte[] Pattern()
    {
        var bytes = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int o = ((y * Width) + x) * 4;
            bytes[o] = (byte)x;
            bytes[o + 1] = (byte)y;
            bytes[o + 2] = (byte)(x ^ y);
            bytes[o + 3] = 255;
        }
        return bytes;
    }
}
