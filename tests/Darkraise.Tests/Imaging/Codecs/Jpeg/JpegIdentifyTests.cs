using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class JpegIdentifyTests
{
    private static readonly (int Id, int Dc, int Ac)[] YccScan = [(1, 0, 0), (2, 0, 0), (3, 0, 0)];

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    // A little-endian TIFF header and an IFD0 holding one entry, tag 0x0112 SHORT = 6.
    private static readonly byte[] Tiff =
    [
        0x49,
        0x49,
        0x2A,
        0,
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
        6,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
    ];

    [Fact]
    public void Identify_reports_header_and_metadata()
    {
        byte[] xmp = Ascii("<x:xmpmeta>packet</x:xmpmeta>");
        byte[] iccFirst = [1, 2, 3, 4, 5, 6, 7];
        byte[] iccSecond = [8, 9, 10];
        byte[] iptc = [0x1C, 0x02, 0x00, 0x00, 0x02, 0x00, 0x04];
        byte[] resource = [.. Ascii("8BIM"), 0x04, 0x04, 0, 0, 0, 0, 0, (byte)iptc.Length, .. iptc, 0];
        var builder = new JpegStreamBuilder()
            .Soi()
            .App(1, [.. Ascii("Exif\0\0"), .. Tiff])
            .App(1, [.. Ascii("http://ns.adobe.com/xap/1.0/\0"), .. xmp])
            .App(2, [.. Ascii("ICC_PROFILE\0"), 1, 2, .. iccFirst])
            .App(2, [.. Ascii("ICC_PROFILE\0"), 2, 2, .. iccSecond])
            .App(13, [.. Ascii("Photoshop 3.0\0"), .. resource])
            .Dqt(0)
            .Sof(0xC0, 8, 17, 9, (1, 2, 2, 0), (2, 1, 1, 0), (3, 1, 1, 0))
            .Dht(0, 0)
            .Dht(1, 0)
            .Sos(YccScan);
        int sosEnd = builder.Length;
        var source = new CountingSource(builder.Raw(0x12, 0x34, 0x56, 0x78).Eoi().ToArray());

        ImageInfo info = new JpegCodec().Identify(source, DecodeLimits.Default, default);

        Assert.Equal("jpeg", info.FormatId);
        Assert.Equal((17, 9), (info.Width, info.Height));
        Assert.Equal(PixelFormat.Rgb8, info.PixelFormat);
        Assert.Equal(8, info.BitsPerSample);
        Assert.Equal(1, info.FrameCount);
        Assert.Equal(6, info.Orientation);
        Assert.Equal(Tiff, info.Exif);
        Assert.Equal(xmp, info.Xmp);
        Assert.Equal<byte[]>([.. iccFirst, .. iccSecond], info.IccProfile);
        Assert.Equal(iptc, info.Iptc);
        Assert.Empty(info.Warnings);
        Assert.Equal(sosEnd, source.Furthest);
    }

    public static TheoryData<int, int, int, bool, PixelFormat, int> Formats() =>
        new()
        {
            { 0xC0, 8, 1, false, PixelFormat.Gray8, 8 },
            { 0xC1, 12, 3, false, PixelFormat.Rgb16, 12 },
            { 0xC3, 2, 1, false, PixelFormat.Gray8, 2 },
            { 0xC3, 16, 1, false, PixelFormat.Gray16, 16 },
            { 0xC0, 8, 4, true, new PixelFormat(ColorModel.Cmyk, SampleType.UInt8, inverted: true), 8 },
            { 0xC0, 8, 4, false, PixelFormat.Cmyk8, 8 },
        };

    [Theory]
    [MemberData(nameof(Formats))]
    public void Identify_formats(int marker, int precision, int count, bool adobe, PixelFormat expected, int bits)
    {
        bool lossless = marker == 0xC3;
        (int Id, int H, int V, int Q)[] components = [.. Enumerable.Range(1, count).Select(id => (id, 1, 1, 0))];
        var builder = new JpegStreamBuilder().Soi();
        if (adobe)
            builder.App(14, [.. Ascii("Adobe"), 0, 100, 0, 0, 0, 0, 2]);
        byte[] file = builder
            .Dqt(0, precision: precision > 8 ? 1 : 0)
            .Sof(marker, precision, 5, 3, components)
            .Dht(0, 0)
            .Dht(1, 0)
            .Sos([.. components.Select(c => (c.Id, 0, 0))], ss: lossless ? 1 : 0, se: lossless ? 0 : 63)
            .Eoi()
            .ToArray();

        ImageInfo info = new JpegCodec().Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);

        Assert.Equal(expected, info.PixelFormat);
        Assert.Equal(adobe, info.PixelFormat.Inverted);
        Assert.Equal(bits, info.BitsPerSample);
    }

    [Fact]
    public void Sniff_and_registry()
    {
        var codec = new JpegCodec();
        Assert.True(codec.Sniff([0xFF, 0xD8, 0xFF]));
        Assert.False(codec.Sniff([0xFF, 0xD8, 0x00]));
        Assert.False(codec.Sniff([0xFF, 0xD8]));
        Assert.Equal(3, codec.SniffLength);
        Assert.Equal(CodecCapabilities.Decode | CodecCapabilities.Encode, codec.Capabilities);
        Assert.Equal(
            MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc,
            codec.MetadataSupport
        );
        Assert.Equal([PixelFormat.Gray8, PixelFormat.Rgb8, PixelFormat.Rgba8, PixelFormat.Bgra8], codec.EncodeFormats);

        CodecRegistry registry = CodecRegistry.CreateDefault();
        foreach (string extension in new[] { ".jpg", ".jpeg", ".jpe", ".jfif" })
            Assert.IsType<JpegCodec>(Assert.Single(registry.Codecs, c => c.Format.Extensions.Contains(extension)));
        Assert.Equal("jpeg", registry.Detect(ByteSource.FromMemory(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }))?.Id);
        Assert.IsType<JpegCodec>(registry.Find("jpeg", CodecCapabilities.Decode));
    }

    // Records the furthest byte any read reached.
    private sealed class CountingSource(byte[] data) : IByteSource
    {
        public long Furthest { get; private set; }
        public long Length => data.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int count = (int)Math.Max(0, Math.Min(destination.Length, data.Length - offset));
            data.AsSpan((int)offset, count).CopyTo(destination);
            Furthest = Math.Max(Furthest, offset + count);
            return count;
        }

        public void Dispose() { }
    }
}
