using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class TileRasterSinkTests
{
    private static TileStore NewStore() => TileStore.CreateForTests(512L * 1024 * 1024);

    public static TheoryData<int, int, string> Shapes() =>
        new()
        {
            { 300, 600, "bgra8" },
            { 600, 300, "bgra16" },
            { 256, 256, "bgra8" },
            { 1, 513, "bgra16" },
        };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AnyRowChunking_WritesTheTilesTheBandLoopWrites(int width, int height, string depth)
    {
        var format = depth == "bgra8" ? TileFormat.Bgra8 : TileFormat.Bgra16;
        int stride = width * format.BytesPerPixel;
        var pixels = new byte[stride * height];
        new Random(width * 31 + height).NextBytes(pixels);
        var store = NewStore();

        var expected = BandLoop(store, new SizeI(width, height), format, pixels, stride, out var expectedDelta);
        using var sink = new TileRasterSink(store);
        sink.Begin(new SizeI(width, height), format);
        int[] chunks = [1, 7, 256, 3, 100];
        for (int y = 0, c = 0; y < height; c++)
        {
            int rows = Math.Min(chunks[c % chunks.Length], height - y);
            sink.WriteRows(y, rows, pixels.AsSpan(y * stride, rows * stride), stride);
            y += rows;
        }
        var actual = sink.Complete(out var actualDelta);

        try
        {
            Assert.Equal(format, actual.Format);
            Assert.Equal(expected.Size, actual.Surface.Size);
            for (int ty = 0; ty * 256 < height; ty++)
            for (int tx = 0; tx * 256 < width; tx++)
            {
                using var a = expected.ReadTile(new TileIndex(tx, ty));
                using var b = actual.Surface.ReadTile(new TileIndex(tx, ty));
                Assert.True(a.Pixels.SequenceEqual(b.Pixels), $"tile ({tx},{ty}) differs");
            }
        }
        finally
        {
            expectedDelta.ReleaseAfters();
            actualDelta.ReleaseAfters();
        }
    }

    [Fact]
    public void RowsThatAllTakeTheDirectPath_NeverRentTheBandBuffer()
    {
        var size = new SizeI(300, 600);
        int stride = size.Width * 4;
        using var sink = new TileRasterSink(NewStore());
        sink.Begin(size, TileFormat.Bgra8);

        sink.WriteRows(0, size.Height, new byte[stride * size.Height], stride);

        Assert.False(sink.HoldsBandBufferForTest);
    }

    [Fact]
    public void ARowThatNeedsTheCopy_RentsTheBandBuffer()
    {
        var size = new SizeI(300, 600);
        int stride = size.Width * 4;
        using var sink = new TileRasterSink(NewStore());
        sink.Begin(size, TileFormat.Bgra8);

        sink.WriteRows(0, 1, new byte[stride], stride);

        Assert.True(sink.HoldsBandBufferForTest);
    }

    [Fact]
    public void AWiderStride_IsRepackedToTheImageWidth()
    {
        var store = NewStore();
        var size = new SizeI(3, 2);
        byte[] padded = new byte[2 * 20];
        for (int i = 0; i < 12; i++)
        {
            padded[i] = (byte)(i + 1);
            padded[20 + i] = (byte)(i + 101);
        }
        using var sink = new TileRasterSink(store);
        sink.Begin(size, TileFormat.Bgra8);
        sink.WriteRows(0, 2, padded, 20);
        var image = sink.Complete(out var delta);
        try
        {
            using var lease = image.Surface.ReadTile(new TileIndex(0, 0));
            Assert.Equal(padded[..12], lease.Pixels[..12].ToArray());
            Assert.Equal(padded[20..32], lease.Pixels[(256 * 4)..((256 * 4) + 12)].ToArray());
        }
        finally
        {
            delta.ReleaseAfters();
        }
    }

    [Fact]
    public void RowsOutOfOrder_AreRefused()
    {
        using var sink = new TileRasterSink(NewStore());
        sink.Begin(new SizeI(4, 4), TileFormat.Bgra8);
        Assert.Throws<InvalidOperationException>(() => sink.WriteRows(1, 1, new byte[16], 16));
    }

    [Fact]
    public void CompletingEarly_IsRefused()
    {
        using var sink = new TileRasterSink(NewStore());
        sink.Begin(new SizeI(4, 4), TileFormat.Bgra8);
        sink.WriteRows(0, 2, new byte[32], 16);
        Assert.Throws<InvalidOperationException>(() => sink.Complete(out _));
    }

    [Fact]
    public void AnUnsupportedFormat_IsRefused()
    {
        using var sink = new TileRasterSink(NewStore());
        Assert.Throws<ArgumentException>(() => sink.Begin(new SizeI(4, 4), TileFormat.Alpha8));
    }

    [Fact]
    public void AnOversizedImage_IsRefusedBeforeAnythingIsAllocated()
    {
        using var sink = new TileRasterSink(NewStore());
        Assert.ThrowsAny<FileFormatException>(() => sink.Begin(new SizeI(400_000, 400_000), TileFormat.Bgra8));
    }

    [Fact]
    public void DisposingWithoutCompleting_ReturnsThePoolToBaseline()
    {
        var store = NewStore();
        long before = store.Pool.ResidentBytes;
        using (var sink = new TileRasterSink(store))
        {
            sink.Begin(new SizeI(600, 300), TileFormat.Bgra8);
            sink.WriteRows(0, 300, new byte[600 * 4 * 300], 600 * 4);
        }
        Assert.Equal(before, store.Pool.ResidentBytes);
    }

    private static TileSurface BandLoop(
        TileStore store,
        SizeI size,
        TileFormat format,
        byte[] pixels,
        int stride,
        out TileDeltaSet delta
    )
    {
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        for (int y = 0; y < size.Height; y += 256)
        {
            int rows = Math.Min(256, size.Height - y);
            SurfaceIngest.WriteBands(writer, pixels.AsSpan(y * stride, rows * stride), y, rows, stride, format);
        }
        return writer.Complete(out delta);
    }

    [Fact]
    public void ADecodersImage_ReleasedUnadopted_ReturnsThePoolToBaseline()
    {
        var store = NewStore();
        long baseline = store.Pool.ResidentBytes;
        using (var sink = new TileRasterSink(store))
        {
            new FixtureRawDecoder().DecodeCameraSpace(
                FixtureRawDecoder.StandIn("pool"),
                sink,
                TestContext.Current.CancellationToken
            );
            sink.Complete(out var delta);
            Assert.True(store.Pool.ResidentBytes > baseline);
            delta.ReleaseAfters();
        }
        Assert.Equal(baseline, store.Pool.ResidentBytes);
    }

    [Theory]
    [InlineData(300, 600, 600)]
    [InlineData(256, 512, 512)]
    [InlineData(300, 700, 256)]
    [InlineData(300, 700, 100)]
    public void WholeBandsInFewCalls_WriteTheTilesTheBandLoopWrites(int width, int height, int rowsPerCall)
    {
        var format = TileFormat.Bgra8;
        int stride = width * format.BytesPerPixel;
        var pixels = new byte[stride * height];
        new Random(width + height + rowsPerCall).NextBytes(pixels);
        var store = NewStore();
        var expected = BandLoop(store, new SizeI(width, height), format, pixels, stride, out var expectedDelta);
        using var sink = new TileRasterSink(store);
        sink.Begin(new SizeI(width, height), format);
        for (int y = 0; y < height; y += rowsPerCall)
        {
            int rows = Math.Min(rowsPerCall, height - y);
            sink.WriteRows(y, rows, pixels.AsSpan(y * stride, rows * stride), stride);
        }
        var actual = sink.Complete(out var actualDelta);
        AssertSameTiles(expected, actual.Surface, width, height, expectedDelta, actualDelta);
    }

    // A padded stride is not a whole band's contiguous run: the sink must copy each row's image bytes and leave the
    // padding behind, because SurfaceIngest.WriteBands takes the image width from the stride.
    [Theory]
    [InlineData(300, 600, 600)]
    [InlineData(300, 700, 256)]
    [InlineData(256, 512, 512)]
    public void WholeBandsWithPaddedRows_WriteTheTilesOfTheUnpaddedImage(int width, int height, int rowsPerCall)
    {
        var format = TileFormat.Bgra8;
        int tight = width * format.BytesPerPixel;
        int stride = tight + 16;
        var pixels = new byte[tight * height];
        new Random(width + height + rowsPerCall).NextBytes(pixels);
        var padded = new byte[stride * height];
        Array.Fill(padded, (byte)0xCD); // not zero: zero padding written into an uncovered tile column looks like the fill
        for (int y = 0; y < height; y++)
            pixels.AsSpan(y * tight, tight).CopyTo(padded.AsSpan(y * stride, tight));
        var store = NewStore();
        var expected = BandLoop(store, new SizeI(width, height), format, pixels, tight, out var expectedDelta);
        using var sink = new TileRasterSink(store);
        sink.Begin(new SizeI(width, height), format);
        for (int y = 0; y < height; y += rowsPerCall)
        {
            int rows = Math.Min(rowsPerCall, height - y);
            sink.WriteRows(y, rows, padded.AsSpan(y * stride, rows * stride), stride);
        }
        var actual = sink.Complete(out var actualDelta);
        AssertSameTiles(expected, actual.Surface, width, height, expectedDelta, actualDelta);
    }

    [Theory]
    [InlineData(300, 300, "rgb8", 1)]
    [InlineData(300, 200, "bgra8", 6)]
    public void CodecSink_GivesTheSameSurfaceAsTheRasterPath(int width, int height, string source, int orientation)
    {
        PixelFormat format = source == "rgb8" ? PixelFormat.Rgb8 : PixelFormat.Bgra8;
        int stride = format.MinStride(0, width);
        var rows = new byte[stride * height];
        new Random(width * height + orientation).NextBytes(rows);
        int bgraStride = width * TileFormat.Bgra8.BytesPerPixel;
        var bgra = new byte[bgraStride * height];
        PixelConverter.ConvertRows(format, rows, stride, PixelFormat.Bgra8, bgra, bgraStride, width, height);
        var store = NewStore();

        using var raster = new TileRasterSink(store);
        raster.Begin(new SizeI(width, height), TileFormat.Bgra8, orientation);
        raster.WriteRows(0, height, bgra, bgraStride);
        var expected = raster.Complete(out var expectedDelta);

        using var codec = new TileRasterSink(store);
        IPixelSink sink = codec.AsCodecSink();
        sink.Begin(new ImageHeader(new SizeI(width, height), format, orientation, null, new RectI(0, 0, width, height)));
        sink.WriteRows(0, 0, height, rows, stride);
        var actual = codec.Complete(out var actualDelta);

        Assert.Equal(expected.ExifOrientation, actual.ExifOrientation);
        Assert.Equal(expected.Format, actual.Format);
        var destination = orientation >= 5 ? (height, width) : (width, height);
        AssertSameTiles(expected.Surface, actual.Surface, destination.Item1, destination.Item2, expectedDelta, actualDelta);
    }

    private static void AssertSameTiles(
        TileSurface expected,
        TileSurface actual,
        int width,
        int height,
        TileDeltaSet expectedDelta,
        TileDeltaSet actualDelta
    )
    {
        try
        {
            for (int ty = 0; ty * 256 < height; ty++)
            for (int tx = 0; tx * 256 < width; tx++)
            {
                using var a = expected.ReadTile(new TileIndex(tx, ty));
                using var b = actual.ReadTile(new TileIndex(tx, ty));
                Assert.True(a.Pixels.SequenceEqual(b.Pixels), $"tile ({tx},{ty}) differs");
            }
        }
        finally
        {
            expectedDelta.ReleaseAfters();
            actualDelta.ReleaseAfters();
        }
    }
}
