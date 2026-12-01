using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class JpegMetadataTests
{
    private const string XmpSignature = "http://ns.adobe.com/xap/1.0/\0";

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    // SOI, the segments, then a one-component baseline frame and its first scan.
    private static byte[] File(Func<JpegStreamBuilder, JpegStreamBuilder> segments) =>
        segments(new JpegStreamBuilder().Soi())
            .Dqt(0)
            .Sof(0xC0, 8, 8, 8, (1, 1, 1, 0))
            .Dht(0, 0)
            .Dht(1, 0)
            .Sos([(1, 0, 0)])
            .Eoi()
            .ToArray();

    private static JpegHeaders Read(byte[] file, DecodeLimits? limits = null) =>
        JpegMarkerReader.ReadHeaders(
            new JpegInput(ByteSource.FromMemory(file)),
            limits ?? DecodeLimits.Default,
            stopAtFirstSos: true,
            default
        );

    private static byte[] Exif(byte[] tiff) => Concat(Ascii("Exif\0\0"), tiff);

    // A TIFF header and an IFD0 holding one entry, tag 0x0112 SHORT = orientation.
    private static byte[] OrientationTiff(int orientation, bool bigEndian)
    {
        byte[] le =
        [
            0x49,
            0x49,
            0x2A,
            0x00,
            8,
            0,
            0,
            0,
            1,
            0,
            0x12,
            0x01,
            3,
            0,
            1,
            0,
            0,
            0,
            (byte)orientation,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
        ];
        byte[] be =
        [
            0x4D,
            0x4D,
            0x00,
            0x2A,
            0,
            0,
            0,
            8,
            0,
            1,
            0x01,
            0x12,
            0,
            3,
            0,
            0,
            0,
            1,
            0,
            (byte)orientation,
            0,
            0,
            0,
            0,
            0,
            0,
        ];
        return bigEndian ? be : le;
    }

    private static byte[] IccChunk(int sequence, int count, byte[] data) =>
        Concat(Ascii("ICC_PROFILE\0"), [(byte)sequence, (byte)count], data);

    private static byte[] Photoshop(byte[] body) => Concat(Ascii("Photoshop 3.0\0"), body);

    // One image resource: signature, id, an empty Pascal name padded to two bytes, size, data, a pad byte when odd.
    private static byte[] Resource(int id, byte[] data) =>
        Concat(
            Ascii("8BIM"),
            [(byte)(id >> 8), (byte)id, 0, 0],
            [(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length],
            data,
            data.Length % 2 == 1 ? [0] : []
        );

    private static byte[] Jfif() => [.. Ascii("JFIF\0"), 1, 2, 1, 0, 72, 0, 72, 0, 0];

    private static byte[] Adobe(int transform) => [.. Ascii("Adobe"), 0, 100, 0, 0, 0, 0, (byte)transform];

    [Fact]
    public void First_exif_wins()
    {
        byte[] a = OrientationTiff(3, bigEndian: false);
        byte[] b = OrientationTiff(6, bigEndian: true);

        JpegMetadata metadata = Read(File(s => s.App(1, Exif(a)).App(1, Exif(b)))).Metadata;

        Assert.Equal(a, metadata.Exif);
        Assert.Equal(3, metadata.Orientation);
    }

    [Theory]
    [InlineData(false, 6, 6)]
    [InlineData(true, 6, 6)]
    [InlineData(false, 8, 8)]
    [InlineData(false, 0, 1)]
    [InlineData(true, 9, 1)]
    public void Orientation_from_exif(bool bigEndian, int stored, int expected)
    {
        JpegMetadata metadata = Read(File(s => s.App(1, Exif(OrientationTiff(stored, bigEndian))))).Metadata;

        Assert.Equal(expected, metadata.Orientation);
    }

    [Fact]
    public void Orientation_is_1_without_exif_or_from_a_broken_one()
    {
        Assert.Equal(1, Read(File(s => s)).Metadata.Orientation);
        Assert.Null(Read(File(s => s)).Metadata.Exif);

        byte[] cut = OrientationTiff(6, bigEndian: false)[..14];
        JpegMetadata broken = Read(File(s => s.App(1, Exif(cut)))).Metadata;
        Assert.Equal(cut, broken.Exif);
        Assert.Equal(1, broken.Orientation);

        byte[] farOffset = OrientationTiff(6, bigEndian: false);
        farOffset[4] = 0xF0;
        Assert.Equal(1, Read(File(s => s.App(1, Exif(farOffset)))).Metadata.Orientation);
    }

    [Fact]
    public void Xmp_standard_only()
    {
        byte[] body = Ascii("<x:xmpmeta>standard</x:xmpmeta>");
        byte[] extended = Concat(Ascii("http://ns.adobe.com/xmp/extension/\0"), Ascii("0123456789ABCDEF0123456789ABCDEF"), body);

        JpegMetadata metadata = Read(
            File(s => s.App(1, extended).App(1, Concat(Ascii(XmpSignature), body)).App(1, Concat(Ascii(XmpSignature), [1, 2])))
        ).Metadata;

        Assert.Equal(body, metadata.Xmp);
        Assert.Null(Read(File(s => s.App(1, extended))).Metadata.Xmp);
    }

    [Fact]
    public void Icc_reassembled_by_sequence()
    {
        byte[] first = [1, 2, 3, 4, 5];
        byte[] second = [6, 7, 8];

        JpegMetadata metadata = Read(File(s => s.App(2, IccChunk(2, 2, second)).App(2, IccChunk(1, 2, first)))).Metadata;

        Assert.Equal(Concat(first, second), metadata.IccProfile);
        Assert.Null(Read(File(s => s.App(2, IccChunk(1, 2, first)))).Metadata.IccProfile);
    }

    [Fact]
    public void Icc_refused_as_jdicc_refuses_it()
    {
        byte[] data = [1, 2, 3];
        // A repeated sequence number, a sequence number past the count, counts that disagree, only empty chunks.
        Assert.Null(Read(File(s => s.App(2, IccChunk(1, 1, data)).App(2, IccChunk(1, 1, data)))).Metadata.IccProfile);
        Assert.Null(Read(File(s => s.App(2, IccChunk(2, 1, data)))).Metadata.IccProfile);
        Assert.Null(Read(File(s => s.App(2, IccChunk(1, 2, data)).App(2, IccChunk(2, 3, data)))).Metadata.IccProfile);
        Assert.Null(Read(File(s => s.App(2, IccChunk(1, 1, [])))).Metadata.IccProfile);
    }

    [Fact]
    public void Iptc_across_app13_segments()
    {
        byte[] iptc = [0x1C, 0x02, 0x00, 0x00, 0x02, 0x00, 0x04];
        byte[] resources = Concat(Resource(0x03ED, [9, 9, 9, 9]), Resource(0x0404, iptc), Resource(0x0406, [7]));
        int split = 15;

        JpegMetadata metadata = Read(
            File(s => s.App(13, Photoshop(resources[..split])).App(13, Photoshop(resources[split..])))
        ).Metadata;

        Assert.Equal(iptc, metadata.Iptc);
        Assert.Null(Read(File(s => s.App(13, Photoshop(Resource(0x03ED, [1, 2]))))).Metadata.Iptc);
    }

    [Fact]
    public void Metadata_over_limit_refused()
    {
        var limits = new DecodeLimits { MaxMetadataBytes = 100 };
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            byte[] file = File(s => s.App(1, Concat(Ascii(XmpSignature), new byte[101])));
            Assert.Throws<ImageLimitExceededException>(() => Read(file, limits));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.InRange(largest, 1, 100);

        Assert.Equal(100, Read(File(s => s.App(1, Concat(Ascii(XmpSignature), new byte[100]))), limits).Metadata.Xmp!.Length);
        Assert.Throws<ImageLimitExceededException>(() =>
            Read(File(s => s.App(1, Exif(new byte[60])).App(1, Concat(Ascii(XmpSignature), new byte[41]))), limits)
        );
        Assert.Null(Read(File(s => s.App(5, new byte[1_000])), limits).Metadata.Xmp);
    }

    [Theory]
    [InlineData(1, "123", false, -1, -1, false, "Gray")]
    [InlineData(3, "123", true, -1, -1, false, "YCbCr")]
    [InlineData(3, "123", false, 0, -1, false, "Rgb")]
    [InlineData(3, "RGB", false, -1, -1, false, "Rgb")]
    [InlineData(3, "123", false, -1, -1, false, "YCbCr")]
    [InlineData(3, "123", false, -1, -1, true, "Rgb")]
    [InlineData(3, "xyz", false, -1, -1, false, "YCbCr")]
    [InlineData(3, "xyz", false, -1, -1, true, "Rgb")]
    [InlineData(3, "RGB", false, 1, -1, false, "YCbCr")]
    [InlineData(3, "123", true, 0, -1, false, "YCbCr")]
    [InlineData(3, "123", false, 7, -1, false, "YCbCr")]
    [InlineData(4, "123", false, 2, -1, false, "Ycck")]
    [InlineData(4, "123", false, 0, -1, false, "Cmyk")]
    [InlineData(4, "123", false, 1, -1, false, "Ycck")]
    [InlineData(4, "123", false, -1, -1, false, "Cmyk")]
    [InlineData(4, "123", false, 2, 0, false, "Cmyk")]
    [InlineData(3, "123", false, 0, 1, false, "YCbCr")]
    public void Colour_space_rules(int count, string ids, bool jfif, int adobe, int secondAdobe, bool lossless, string expected)
    {
        var components = Enumerable
            .Range(0, count)
            .Select(i =>
                (
                    Id: ids == "RGB" ? "RGB"[i]
                    : ids == "xyz" ? 10 + i
                    : 1 + i,
                    H: 1,
                    V: 1,
                    Q: 0
                )
            )
            .ToArray();
        var builder = new JpegStreamBuilder().Soi();
        if (jfif)
            builder.App(0, Jfif());
        if (adobe >= 0)
            builder.App(14, Adobe(adobe));
        if (secondAdobe >= 0)
            builder.App(14, Adobe(secondAdobe));
        builder.Dqt(0).Sof(lossless ? 0xC3 : 0xC0, 8, 8, 8, components).Dht(0, 0).Dht(1, 0);
        byte[] file = builder
            .Sos([.. components.Select(c => (c.Id, 0, 0))], ss: lossless ? 1 : 0, se: lossless ? 0 : 63)
            .Eoi()
            .ToArray();

        JpegHeaders headers = Read(file);

        Assert.Equal(Enum.Parse<JpegColorSpace>(expected), JpegColorSpaceRules.Resolve(headers));
        Assert.Equal(jfif, headers.Jfif is not null);
        Assert.Equal(adobe >= 0, headers.Adobe is not null);
        if (adobe >= 0)
            Assert.Equal(secondAdobe >= 0 ? secondAdobe : adobe, headers.Adobe!.Transform);
    }

    [Fact]
    public void Jfif_and_adobe_fields()
    {
        JpegHeaders headers = Read(File(s => s.App(0, Jfif()).App(14, Adobe(1))));

        Assert.Equal(new JfifInfo(1, 2, 1, 72, 72), headers.Jfif);
        Assert.Equal(new AdobeInfo(100, 0, 0, 1), headers.Adobe);
        Assert.Null(Read(File(s => s.App(0, Jfif()[..13]).App(14, Adobe(1)[..11]))).Jfif);
        Assert.Null(Read(File(s => s.App(14, Adobe(1)[..11]))).Adobe);
    }
}
