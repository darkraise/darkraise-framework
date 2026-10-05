using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class WicEncodeTests
{
    private static TileStore NewStore() => TileStore.CreateForTests(256L * 1024 * 1024);

    private static void Release(TileDeltaSet delta)
    {
        delta.ReleaseAfters();
        delta.Dispose();
    }

    [Theory]
    [InlineData("png")]
    [InlineData("bmp")]
    [InlineData("tiff")]
    public void Encode_Then_Decode_IsLossless_ForLosslessFormats(string kind)
    {
        var factory = new WicFactory();
        var store = NewStore();
        var size = new SizeI(20, 12);
        byte[] px = SyntheticImage.Bgra8(size.Width, size.Height, seed: 7);
        var encoder = new WicEncoder(factory);
        byte[] bytes = kind switch
        {
            "png" => encoder.EncodePng(px, size, TileFormat.Bgra8),
            "bmp" => encoder.EncodeBmp(px, size, TileFormat.Bgra8),
            _ => encoder.EncodeTiff(px, size, TileFormat.Bgra8, TiffCompression.Zip),
        };

        var decoded = new WicDecoder(factory).Decode(bytes, store, out _, out var delta);
        try
        {
            Assert.Equal(size, decoded.Surface.Size);
            using var lease = decoded.Surface.ReadTile(new TileIndex(0, 0));
            Assert.Equal(px[0], lease.Pixels[0]); // B channel round-trips
            Assert.Equal(px[2], lease.Pixels[2]); // R channel round-trips (distinct from B)
        }
        finally
        {
            Release(delta);
        }
    }

    // 16-bit PNG round-trip through the real encoder (Task 4's deferred deep-path closure): BGRA16 tiles
    // swizzle B<->R into WIC 64bppRGBA on encode and back on decode, preserving all four 16-bit channels.
    [Fact]
    public void Encode_16BitPng_RoundTripsThroughRealEncoder()
    {
        var factory = new WicFactory();
        var store = NewStore();
        var size = new SizeI(20, 10);
        byte[] px = SyntheticImage.Bgra16(size.Width, size.Height, seed: 11);

        byte[] png = new WicEncoder(factory).EncodePng(px, size, TileFormat.Bgra16);
        var decoded = new WicDecoder(factory).Decode(png, store, out _, out var delta);
        try
        {
            Assert.Equal(TileFormat.Bgra16, decoded.Format);
            Assert.Equal(size, decoded.Surface.Size);
            using var lease = decoded.Surface.ReadTile(new TileIndex(0, 0));
            for (int i = 0; i < 8; i++)
                Assert.Equal(px[i], lease.Pixels[i]); // top-left BGRA16 pixel (8 bytes) round-trips
        }
        finally
        {
            Release(delta);
        }
    }

    // Every EXIF orientation baked exactly: a 2x3 asymmetric fixture (six distinct pixels) is encoded as a
    // lossless TIFF carrying the orientation tag, decoded, and each destination pixel is checked against the
    // canonical upright arrangement. Dimensions swap for the transposed values (5-8); the reported flag is
    // the original tag (bake-and-report).
    [Theory]
    [InlineData(1, 2, 3, new[] { 0, 1, 2, 3, 4, 5 })] // normal
    [InlineData(2, 2, 3, new[] { 1, 0, 3, 2, 5, 4 })] // flip horizontal
    [InlineData(3, 2, 3, new[] { 5, 4, 3, 2, 1, 0 })] // rotate 180
    [InlineData(4, 2, 3, new[] { 4, 5, 2, 3, 0, 1 })] // flip vertical
    [InlineData(5, 3, 2, new[] { 0, 2, 4, 1, 3, 5 })] // transpose
    [InlineData(6, 3, 2, new[] { 4, 2, 0, 5, 3, 1 })] // rotate 90 CW
    [InlineData(7, 3, 2, new[] { 5, 3, 1, 4, 2, 0 })] // transverse
    [InlineData(8, 3, 2, new[] { 1, 3, 5, 0, 2, 4 })] // rotate 90 CCW
    public void Bake_AllOrientations_ProducesUprightPixels(
        int orientation,
        int destW,
        int destH,
        int[] expectedSourceIndex
    )
    {
        var factory = new WicFactory();
        var store = NewStore();
        byte[] src = Fixture2x3(out byte[][] colors);

        byte[] tiff = new WicEncoder(factory).EncodeWithOrientation(
            src,
            new SizeI(2, 3),
            TileFormat.Bgra8,
            GetContainerTiff(),
            orientation
        );

        var decoded = new WicDecoder(factory).Decode(tiff, store, out _, out var delta);
        try
        {
            Assert.Equal(orientation, decoded.ExifOrientation); // bake-and-report: original tag surfaced
            Assert.Equal(new SizeI(destW, destH), decoded.Surface.Size); // dims swap for 5-8
            using var lease = decoded.Surface.ReadTile(new TileIndex(0, 0));
            for (int dy = 0; dy < destH; dy++)
            for (int dx = 0; dx < destW; dx++)
            {
                int k = dy * destW + dx;
                byte[] expected = colors[expectedSourceIndex[k]];
                int off = (dy * TileFormat.TileSize + dx) * 4;
                for (int c = 0; c < 4; c++)
                    Assert.Equal(expected[c], lease.Pixels[off + c]);
            }
        }
        finally
        {
            Release(delta);
        }
    }

    // FR-FILE-12 AC "oriented phone JPEG opens upright": a JPEG stamped with orientation 6 (rotate 90 CW)
    // round-trips its orientation tag and the bake swaps the surface to upright dimensions. Pixel-exactness
    // is covered losslessly by the TIFF theory above; JPEG is lossy, so this asserts the orientation read
    // and the dimension swap, which together prove the bake ran.
    [Fact]
    public void Decode_OrientedJpeg_OpensUpright()
    {
        var factory = new WicFactory();
        var store = NewStore();
        var size = new SizeI(8, 16); // asymmetric so a transpose is observable in the dimensions
        byte[] px = SyntheticImage.Bgra8(size.Width, size.Height, seed: 21);

        byte[] jpeg = new WicEncoder(factory).EncodeWithOrientation(
            px,
            size,
            TileFormat.Bgra8,
            GetContainerJpeg(),
            exifOrientation: 6
        );

        var decoded = new WicDecoder(factory).Decode(jpeg, store, out _, out var delta);
        try
        {
            Assert.Equal(6, decoded.ExifOrientation);
            Assert.Equal(new SizeI(16, 8), decoded.Surface.Size); // 90 CW => width/height swapped
        }
        finally
        {
            Release(delta);
        }
    }

    // The ImageQuality property bag knob is live: a low-quality JPEG of the same source must be strictly
    // smaller than a high-quality one.
    [Fact]
    public void EncodeJpeg_QualityKnob_ChangesOutputSize()
    {
        var factory = new WicFactory();
        var size = new SizeI(64, 64);
        byte[] px = SyntheticImage.Bgra8(size.Width, size.Height, seed: 13);
        var encoder = new WicEncoder(factory);

        byte[] low = encoder.EncodeJpeg(px, size, quality: 10, ChromaSubsampling.Y420);
        byte[] high = encoder.EncodeJpeg(px, size, quality: 95, ChromaSubsampling.Y444);

        Assert.True(low.Length > 0);
        Assert.True(low.Length < high.Length);
    }

    // The TiffCompressionMethod knob is live: ZIP-compressed synthetic content must be strictly smaller
    // than the uncompressed encode, and both must round-trip decode.
    [Fact]
    public void EncodeTiff_CompressionKnob_ChangesOutputSize()
    {
        var factory = new WicFactory();
        var store = NewStore();
        var size = new SizeI(64, 64);
        byte[] px = SyntheticImage.Bgra8(size.Width, size.Height, seed: 17);
        var encoder = new WicEncoder(factory);

        byte[] none = encoder.EncodeTiff(px, size, TileFormat.Bgra8, TiffCompression.None);
        byte[] zip = encoder.EncodeTiff(px, size, TileFormat.Bgra8, TiffCompression.Zip);
        Assert.True(zip.Length < none.Length);

        var decoded = new WicDecoder(factory).Decode(zip, store, out _, out var delta);
        try
        {
            using var lease = decoded.Surface.ReadTile(new TileIndex(0, 0));
            Assert.Equal(px[0], lease.Pixels[0]);
        }
        finally
        {
            Release(delta);
        }
    }

    // Metadata block copy (FR-FILE-12, M1 slice): re-encoding with Preserve carries the source JPEG's EXIF
    // block (the orientation tag inside it is the observable marker); StripAll writes no blocks, so the
    // re-encoded file reports orientation 1.
    [Theory]
    [InlineData(MetadataPolicy.Preserve, 3)]
    [InlineData(MetadataPolicy.StripAll, 1)]
    public void ReencodeWithMetadata_HonorsPolicy(MetadataPolicy policy, int expectedOrientation)
    {
        var factory = new WicFactory();
        var store = NewStore();
        var size = new SizeI(10, 10); // symmetric-dims source; orientation 3 (180) keeps dims stable
        byte[] px = SyntheticImage.Bgra8(size.Width, size.Height, seed: 29);
        var encoder = new WicEncoder(factory);

        byte[] source = encoder.EncodeWithOrientation(
            px,
            size,
            TileFormat.Bgra8,
            GetContainerJpeg(),
            exifOrientation: 3
        );

        byte[] reencoded = encoder.ReencodeWithMetadata(
            px,
            size,
            TileFormat.Bgra8,
            GetContainerJpeg(),
            source,
            policy
        );

        var decoded = new WicDecoder(factory).Decode(reencoded, store, out _, out var delta);
        try
        {
            Assert.Equal(expectedOrientation, decoded.ExifOrientation);
        }
        finally
        {
            Release(delta);
        }
    }

    // Six distinct BGRA pixels laid out row-major in a 2-wide x 3-tall image; colors[i] is pixel i.
    private static byte[] Fixture2x3(out byte[][] colors)
    {
        colors = new byte[6][];
        for (int i = 0; i < 6; i++)
        {
            colors[i] = new byte[]
            {
                (byte)(10 + i * 30), // B
                (byte)(20 + i * 30), // G
                (byte)(200 - i * 30), // R (distinct from B)
                255, // A
            };
        }
        var buffer = new byte[2 * 3 * 4];
        for (int i = 0; i < 6; i++)
            Array.Copy(colors[i], 0, buffer, i * 4, 4);
        return buffer;
    }

    private static Guid GetContainerTiff() => new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3"); // GUID_ContainerFormatTiff

    private static Guid GetContainerJpeg() => new("19e4a5aa-5662-4fc5-a0c0-1758028e1057"); // GUID_ContainerFormatJpeg

    // Cross-container metadata (FR-FILE-12, owner decision 2026-08-09: Preserve rebuilds the blocks for
    // the destination container rather than dropping them). MEASURED before this was implemented: WIC's
    // IWICMetadataBlockWriter.InitializeFromBlockReader — the whole-store copy the same-container path
    // uses — carries NOTHING across containers and reports no error, so a JPEG exported as TIFF came
    // back orientation 1.
    //
    // ⚠ WHAT THIS DOES AND DOES NOT COVER. Orientation lives in IFD0, so this exercises the per-tag
    // half of the rebuild only. Emptying the sub-block list (exif/gps/xmp) leaves this test GREEN —
    // measured — so the sub-block half is carried but UNMEASURED. Closing it needs a source that
    // actually holds an Exif sub-IFD or an XMP packet, which neither EncodeWithOrientation nor any
    // synthetic fixture here can currently produce.
    [Theory]
    [InlineData("jpeg", "tiff")]
    [InlineData("tiff", "jpeg")]
    public void ReencodeWithMetadata_AcrossContainers_RebuildsTheBlocks(string from, string to)
    {
        var factory = new WicFactory();
        var store = NewStore();
        var size = new SizeI(10, 10); // symmetric dims: orientation 3 (180) keeps them stable
        byte[] px = SyntheticImage.Bgra8(size.Width, size.Height, seed: 31);
        var encoder = new WicEncoder(factory);
        Guid source = from == "jpeg" ? GetContainerJpeg() : GetContainerTiff();
        Guid destination = to == "jpeg" ? GetContainerJpeg() : GetContainerTiff();

        byte[] original = encoder.EncodeWithOrientation(
            px,
            size,
            TileFormat.Bgra8,
            source,
            exifOrientation: 3
        );
        // The control: the source really does carry the tag, so a failure below is the transfer and
        // not a source that never had it.
        Assert.Equal(3, DecodeOrientation(factory, store, original));

        byte[] reencoded = encoder.ReencodeWithMetadata(
            px,
            size,
            TileFormat.Bgra8,
            destination,
            original,
            MetadataPolicy.Preserve
        );

        Assert.Equal(3, DecodeOrientation(factory, store, reencoded));
    }

    private static int DecodeOrientation(WicFactory factory, TileStore store, byte[] bytes)
    {
        var decoded = new WicDecoder(factory).Decode(bytes, store, out _, out var delta);
        try
        {
            return decoded.ExifOrientation;
        }
        finally
        {
            Release(delta);
        }
    }
}
