using Darkraise.Imaging.Codecs;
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
    [InlineData(1, true, false, false)]
    [InlineData(3, true, false, false)]
    [InlineData(6, true, false, false)]
    [InlineData(8, false, false, false)]
    [InlineData(6, true, false, true)]
    [InlineData(8, false, false, true)]
    [InlineData(6, true, true, false)]
    [InlineData(8, false, true, true)]
    public async Task Sink_BakesOrientation_LikeWriteBandOriented(int orientation, bool wholeImage, bool wide, bool padded)
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        int tight = Width * format.BytesPerPixel;
        byte[] source = Pattern(tight);
        int stride = padded ? tight + 16 : tight;
        byte[] fed = source;
        if (padded)
        {
            // Not zero: zero padding baked into an uncovered tile column would look like the fill.
            fed = new byte[stride * Height];
            Array.Fill(fed, (byte)0xCD);
            for (int row = 0; row < Height; row++)
                source.AsSpan(row * tight, tight).CopyTo(fed.AsSpan(row * stride, tight));
        }

        DecodedImage viaSink;
        TileDeltaSet sinkDelta;
        using (var sink = new TileRasterSink(engine.Store))
        {
            sink.Begin(new SizeI(Width, Height), format, orientation);
            // Whole image in one call: two aligned bands take the fast path, then the last 8 rows.
            // Uneven chunks: the sink must regroup them into 256-row bands before baking.
            int y = 0;
            foreach (int rows in wholeImage ? new[] { Height } : new[] { 100, 300, 120 })
            {
                sink.WriteRows(y, rows, fed.AsSpan(y * stride, rows * stride), stride);
                y += rows;
            }
            viaSink = sink.Complete(out sinkDelta);
        }

        var (transpose, flipX, flipY) = ExifOrientationTransform.For(orientation);
        var destSize = transpose ? new SizeI(Height, Width) : new SizeI(Width, Height);
        var expected = TileSurface.CreateUniform(destSize, format, 0ul, engine.Store);
        using var writer = new SurfaceWriter(expected, engine.Store);
        for (int band = 0; band < Height; band += TileFormat.TileSize)
        {
            int rows = Math.Min(TileFormat.TileSize, Height - band);
            SurfaceIngest.WriteBandOriented(
                writer,
                source.AsSpan(band * tight, rows * tight),
                band,
                rows,
                tight,
                format,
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

    private static byte[] Pattern(int tight)
    {
        var bytes = new byte[tight * Height];
        new Random(tight).NextBytes(bytes);
        return bytes;
    }
}
