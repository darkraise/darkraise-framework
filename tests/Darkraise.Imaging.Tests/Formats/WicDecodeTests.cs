using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class WicDecodeTests
{
    private static TileStore NewStore() => TileStore.CreateForTests(256L * 1024 * 1024);

    // The decode hands back a live tile-delta the caller (Task 6) owns; in isolation the test drops
    // the writer refs (ReleaseAfters) then the pre-image refs (Dispose) to return the pool to baseline.
    private static void Release(TileDeltaSet delta)
    {
        delta.ReleaseAfters();
        delta.Dispose();
    }

    [Fact]
    public void Decode_Png_RoundTripsSyntheticPixels()
    {
        var store = NewStore();
        var size = new SizeI(17, 9);
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 42);
        byte[] png = PngBuilder.FromBgra8(pixels, size);

        var decoded = new WicDecoder(new WicFactory()).Decode(
            png,
            store,
            out int frames,
            out var delta
        );
        try
        {
            Assert.Equal(1, frames);
            Assert.Equal(size, decoded.Surface.Size);
            Assert.Equal(TileFormat.Bgra8, decoded.Format);
            using var lease = decoded.Surface.ReadTile(new TileIndex(0, 0));
            for (int i = 0; i < 4; i++)
                Assert.Equal(pixels[i], lease.Pixels[i]); // top-left BGRA pixel round-trips (R != B)
        }
        finally
        {
            Release(delta);
        }
    }

    [Fact]
    public void Decode_RejectsOversizedDeclaredDimensions_BeforeAllocation()
    {
        var store = NewStore();
        byte[] hostile = MalformedImages.PngWithDeclaredDims(40_000, 40_000); // header lies; > MaxAxisPixels
        Assert.Throws<MalformedFileException>(() =>
            new WicDecoder(new WicFactory()).Decode(hostile, store, out _, out _)
        );
        Assert.Equal(0, store.Pool.ResidentBytes); // nothing allocated before the size check
    }

    [Fact]
    public void Decode_MultiTileImage_WritesAcrossTileAndBandBoundaries()
    {
        var store = NewStore();
        var size = new SizeI(300, 300); // 2x2 tiles; band boundary at row 256 aligns with tile boundary
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 7);
        byte[] png = PngBuilder.FromBgra8(pixels, size);

        var decoded = new WicDecoder(new WicFactory()).Decode(png, store, out _, out var delta);
        try
        {
            Assert.Equal(new SizeI(300, 300), decoded.Surface.Size);
            Assert.Equal(2, decoded.Surface.TilesX);
            Assert.Equal(2, decoded.Surface.TilesY);
            AssertPixel(decoded.Surface, pixels, size, 0, 0);
            AssertPixel(decoded.Surface, pixels, size, 299, 299); // last pixel of the bottom-right tile
            AssertPixel(decoded.Surface, pixels, size, 260, 40); // straddles tile column 1, band 1
        }
        finally
        {
            Release(delta);
        }
    }

    [Fact]
    public void Decode_NonTileAlignedDimensions_RoundTrips()
    {
        var store = NewStore();
        var size = new SizeI(130, 70);
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 99);
        byte[] png = PngBuilder.FromBgra8(pixels, size);

        var decoded = new WicDecoder(new WicFactory()).Decode(png, store, out _, out var delta);
        try
        {
            AssertPixel(decoded.Surface, pixels, size, 129, 69);
        }
        finally
        {
            Release(delta);
        }
    }

    [Fact]
    public void Decode_CorruptStream_ThrowsMalformedFileException()
    {
        var store = NewStore();
        byte[] corrupt = MalformedImages.CorruptStream();
        Assert.Throws<MalformedFileException>(() =>
            new WicDecoder(new WicFactory()).Decode(corrupt, store, out _, out _)
        );
    }

    [Fact]
    public void Decode_Bmp_RoundTripsSyntheticPixels()
    {
        var store = NewStore();
        var size = new SizeI(24, 12);
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 5);
        byte[] bmp = BmpBuilder.FromBgra8(pixels, size);

        var decoded = new WicDecoder(new WicFactory()).Decode(
            bmp,
            store,
            out int frames,
            out var delta
        );
        try
        {
            Assert.Equal(1, frames);
            Assert.Equal(size, decoded.Surface.Size);
            using var lease = decoded.Surface.ReadTile(new TileIndex(0, 0));
            Assert.Equal(pixels[0], lease.Pixels[0]); // B channel round-trips
            Assert.Equal(pixels[2], lease.Pixels[2]); // R channel round-trips
        }
        finally
        {
            Release(delta);
        }
    }

    [Fact]
    public void Decode_Png16Bit_SwizzlesRgbaToBgra()
    {
        var store = NewStore();
        var size = new SizeI(20, 10);
        byte[] pixels = SyntheticImage.Bgra16(size.Width, size.Height, seed: 11);
        byte[] png = PngBuilder.FromBgra16(pixels, size);

        var decoded = new WicDecoder(new WicFactory()).Decode(png, store, out _, out var delta);
        try
        {
            Assert.Equal(TileFormat.Bgra16, decoded.Format);
            using var lease = decoded.Surface.ReadTile(new TileIndex(0, 0));
            for (int i = 0; i < 8; i++)
                Assert.Equal(pixels[i], lease.Pixels[i]); // BGRA16 top-left pixel round-trips (R != B)
        }
        finally
        {
            Release(delta);
        }
    }

    [Fact]
    public void Decode_ReleasingDelta_ReturnsPoolToBaseline()
    {
        var store = NewStore();
        var size = new SizeI(300, 300);
        byte[] png = PngBuilder.FromBgra8(SyntheticImage.Bgra8(300, 300, seed: 3), size);

        var decoded = new WicDecoder(new WicFactory()).Decode(png, store, out _, out var delta);
        Assert.True(store.Pool.ResidentBytes > 0); // tiles allocated during ingest
        using (var lease = decoded.Surface.ReadTile(new TileIndex(0, 0)))
            Assert.Equal(TileFormat.Bgra8, lease.Format);
        Release(delta);
        Assert.Equal(0, store.Pool.ResidentBytes); // decode + release + surface out of scope => baseline
    }

    [Fact]
    public void Decode_PngWithoutExif_ReportsOrientationOne()
    {
        var store = NewStore();
        byte[] png = PngBuilder.FromBgra8(SyntheticImage.Bgra8(8, 8, seed: 2), new SizeI(8, 8));

        var decoded = new WicDecoder(new WicFactory()).Decode(png, store, out _, out var delta);
        try
        {
            Assert.Equal(1, decoded.ExifOrientation); // PNG carries no EXIF orientation
        }
        finally
        {
            Release(delta);
        }
    }

    private static void AssertPixel(TileSurface surface, byte[] pixels, SizeI size, int x, int y)
    {
        int tx = x / TileFormat.TileSize,
            ty = y / TileFormat.TileSize;
        int ix = x % TileFormat.TileSize,
            iy = y % TileFormat.TileSize;
        using var lease = surface.ReadTile(new TileIndex(tx, ty));
        int tileOffset = (iy * TileFormat.TileSize + ix) * 4;
        int srcOffset = (y * size.Width + x) * 4;
        for (int c = 0; c < 4; c++)
            Assert.Equal(pixels[srcOffset + c], lease.Pixels[tileOffset + c]);
    }
}
