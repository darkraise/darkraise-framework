using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// A still with ICC, EXIF or XMP is assembled as libwebpmux assembles WebPEncode's output; the corpus's meta- cases pin
// the bytes, these tests the structure and what a decoder reads back.
public sealed class WebPMuxWriterTests
{
    private const uint IccFlag = 0x20;
    private const uint AlphaFlag = 0x10;
    private const uint ExifFlag = 0x08;
    private const uint XmpFlag = 0x04;

    // Odd sizes, so each chunk carries a padding byte.
    private static readonly byte[] Icc = [1, 2, 3, 4, 5, 6, 7];
    private static readonly byte[] Xmp = "<x/>\n"u8.ToArray();

    private static readonly Lazy<WebPEncodeCorpus> Corpus = new(() =>
        WebPEncodeCorpus.Load(VerificationAssets.Path("conformance/webp-encode"))
    );

    // The webp-encode corpus's stills (one source frame), for the acceptance facts.
    internal static IEnumerable<string> StillCases() => Corpus.Value.Cases.Where(c => c.Sources.Count == 1).Select(c => c.Id);

    // lossless, the last pixel's alpha.
    public static TheoryData<bool, byte> Stills() =>
        new()
        {
            { false, 255 },
            { false, 128 },
            { true, 128 },
        };

    [Theory]
    [MemberData(nameof(Stills))]
    public void Metadata_round_trip(bool lossless, byte lastAlpha)
    {
        byte[] exif = ExifOrientation.Stamp(ExifOrientation.Stamp(null, 2), 1)!;
        Assert.Equal(1, ExifOrientation.Read(exif));

        ImageInfo info = Identify(Encode(lossless, lastAlpha, PixelFormat.Rgba8, 6, new ImageMetadata(Icc, exif, Xmp)));

        Assert.Equal(Icc, info.IccProfile);
        Assert.Equal(Xmp, info.Xmp);
        Assert.Equal(6, ExifOrientation.Read(info.Exif));
        Assert.Equal(6, info.Orientation);
    }

    [Fact]
    public void Chunk_order_and_flags()
    {
        var all = new ImageMetadata(Icc, ExifOrientation.Stamp(null, 5), Xmp, Iptc: [9, 9]);
        WebPListing lossy = WebPTestReader.List(Encode(false, 128, PixelFormat.Rgba8, 1, all));
        Assert.Equal(["VP8X", "ICCP", "ALPH", "VP8 ", "EXIF", "XMP "], lossy.Chunks.Select(c => c.FourCc));
        Assert.Equal(IccFlag | AlphaFlag | ExifFlag | XmpFlag, lossy.VP8XFlags);
        Assert.Equal((24, 20), (lossy.CanvasWidth, lossy.CanvasHeight));

        // A VP8L image's own alpha sets the flag; an opaque one does not.
        WebPListing lossless = WebPTestReader.List(Encode(true, 128, PixelFormat.Rgba8, 1, all));
        Assert.Equal(["VP8X", "ICCP", "VP8L", "EXIF", "XMP "], lossless.Chunks.Select(c => c.FourCc));
        Assert.Equal(IccFlag | AlphaFlag | ExifFlag | XmpFlag, lossless.VP8XFlags);
        WebPListing opaque = WebPTestReader.List(Encode(true, 255, PixelFormat.Rgba8, 1, new ImageMetadata(Xmp: Xmp)));
        Assert.Equal(["VP8X", "VP8L", "XMP "], opaque.Chunks.Select(c => c.FourCc));
        Assert.Equal(XmpFlag, opaque.VP8XFlags);

        // IPTC alone is not written: the simple format.
        WebPListing iptc = WebPTestReader.List(Encode(false, 255, PixelFormat.Rgba8, 1, new ImageMetadata(Iptc: [9, 9])));
        Assert.Equal(["VP8 "], iptc.Chunks.Select(c => c.FourCc));
        Assert.Equal(0u, iptc.VP8XFlags);
    }

    [Fact]
    public void Orientation_without_exif()
    {
        byte[] file = Encode(false, 255, PixelFormat.Rgba8, 3, null);

        WebPListing listing = WebPTestReader.List(file);
        Assert.Equal(["VP8X", "VP8 ", "EXIF"], listing.Chunks.Select(c => c.FourCc));
        Assert.Equal(ExifFlag, listing.VP8XFlags);
        Assert.Equal(ExifOrientation.Stamp(null, 3), Identify(file).Exif);
    }

    [Theory]
    [MemberData(nameof(Stills))]
    public void Rgba_equals_bgra(bool lossless, byte lastAlpha)
    {
        var metadata = new ImageMetadata(Icc, Xmp: Xmp);
        byte[] rgba = Encode(lossless, lastAlpha, PixelFormat.Rgba8, 1, metadata);
        byte[] bgra = Encode(lossless, lastAlpha, PixelFormat.Bgra8, 1, metadata);

        Assert.Equal(rgba, bgra);
        Assert.Equal("VP8X", WebPTestReader.List(rgba).Chunks[0].FourCc);
    }

    private static ImageInfo Identify(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new WebPCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
    }

    // A 24x20 colour gradient in the given format, opaque except the last pixel's alpha.
    private static byte[] Encode(bool lossless, byte lastAlpha, PixelFormat format, int orientation, ImageMetadata? metadata)
    {
        var buffer = EnginePixelBuffer.Allocate(24, 20, format);
        try
        {
            for (int y = 0; y < 20; y++)
            {
                Span<byte> row = buffer.GetRow(0, y)[..(24 * 4)];
                for (int x = 0; x < 24; x++)
                {
                    (byte r, byte b) = ((byte)(10 * x), (byte)(x * y));
                    row[4 * x] = format == PixelFormat.Bgra8 ? b : r;
                    row[4 * x + 1] = (byte)(12 * y);
                    row[4 * x + 2] = format == PixelFormat.Bgra8 ? r : b;
                    row[4 * x + 3] = 255;
                }
            }
            buffer.GetRow(0, 19)[(24 * 4) - 1] = lastAlpha;
            buffer.Orientation = orientation;
            using var output = new MemoryStream();
            new WebPCodec().Encode(
                [new EncodeFrame(buffer, TimeSpan.Zero)],
                output,
                new WebPEncoderOptions { Lossless = lossless, Metadata = metadata },
                CancellationToken.None
            );
            return output.ToArray();
        }
        finally
        {
            buffer.Dispose();
        }
    }
}
