using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Imaging.Codecs;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class WicDecodeCodecTests
{
    private const int W = 37;
    private const int H = 29;
    private const string XmpMarker = "darkraise-wic-codec-test";

    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] IptcCaption = [0x1C, 0x02, 0x78, 0x00, 0x11, .. "darkraise caption"u8];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CodecRegistry Registry() => CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs().Build();

    // The WIC codecs alone: in Registry() the managed JPEG codec outranks WicJpegCodec, so a test of WIC's own JPEG
    // decoding resolves through this one.
    private static CodecRegistry WicRegistry() => new CodecRegistryBuilder().AddWindowsCodecs().Build();

    private static IByteSource Source(byte[] file) => ByteSource.FromMemory(file);

    public static TheoryData<string, int, int, int, int> Regions()
    {
        var data = new TheoryData<string, int, int, int, int>();
        foreach (string image in new[] { "jpeg", "tiff8", "tiff16", "gif", "jpeg-orientation6" })
        {
            data.Add(image, 0, 0, 1, 1);
            data.Add(image, 36, 28, 1, 1);
            data.Add(image, 0, 0, 37, 29);
            data.Add(image, 0, 10, 37, 1);
            data.Add(image, 20, 0, 1, 29);
            data.Add(image, 5, 7, 13, 11);
        }
        return data;
    }

    [Fact]
    public void Detect_NamesEveryWicFormatFromContent()
    {
        CodecRegistry registry = Registry();
        (byte[] File, string Id)[] cases =
        [
            (WicEncoded(Wic.ContainerFormatJpeg), "jpeg"),
            (WicEncoded(Wic.ContainerFormatTiff), "tiff"),
            (Gif(1), "gif"),
        ];
        foreach (var (file, id) in cases)
        {
            Assert.Equal(id, registry.Detect(Source(file))?.Id);
            Assert.Equal(id, registry.Detect(Source(file), ".png")?.Id);
        }

        byte[] png = PngBuilder.FromBgra8(SyntheticImage.Bgra8(W, H, seed: 1), new SizeI(W, H));
        Assert.Equal("png", registry.Detect(Source(png), ".jpg")?.Id);
    }

    [Theory]
    [MemberData(nameof(Regions))]
    public void Region_EqualsTheSameRectangleOfAFullDecode(string image, int x, int y, int width, int height)
    {
        byte[] file = Fixture(image);
        CodecRegistry registry = WicRegistry();
        using var full = new BufferSink();
        ImageInfo info = registry.Decode(Source(file), new DecodeRequest(), full, cancellationToken: Ct);
        using PixelBuffer whole = full.TakeBuffer();

        using PixelBuffer region = registry.DecodeRegion(Source(file), 0, new RectI(x, y, width, height), cancellationToken: Ct);

        Assert.Equal((W, H), (whole.Width, whole.Height));
        Assert.Equal((width, height), (region.Width, region.Height));
        Assert.Equal(whole.Format, region.Format);
        int bpp = whole.Format.BytesPerPixel(0);
        for (int r = 0; r < height; r++)
            Assert.Equal(whole.GetRow(0, y + r).Slice(x * bpp, width * bpp).ToArray(), region.GetRow(0, r).ToArray());

        int orientation = image == "jpeg-orientation6" ? 6 : 1;
        Assert.Equal(orientation, info.Orientation);
        Assert.Equal(orientation, whole.Orientation);
        Assert.Equal(orientation, region.Orientation);
    }

    [Fact]
    public void Identify_ReportsTheConvertedFormatAndBlocks()
    {
        CodecRegistry registry = WicRegistry();
        AssertFormat(registry.Identify(Source(WicEncoded(Wic.ContainerFormatJpeg)), cancellationToken: Ct), PixelFormat.Bgra8, 8);
        AssertFormat(registry.Identify(Source(WicEncoded(Wic.ContainerFormatTiff)), cancellationToken: Ct), PixelFormat.Bgra8, 8);
        AssertFormat(
            registry.Identify(Source(WicEncoded(Wic.ContainerFormatTiff, deep: true)), cancellationToken: Ct),
            PixelFormat.Rgba16,
            16
        );

        byte[] cmyk = CmykJpeg();
        AssertFormat(registry.Identify(Source(cmyk), cancellationToken: Ct), PixelFormat.Bgra8, 8);
        using (PixelBuffer decoded = registry.DecodeToBuffer(Source(cmyk), cancellationToken: Ct))
            Assert.Equal(PixelFormat.Bgra8, decoded.Format);

        ImageInfo tagged = registry.Identify(Source(WithBlocks(WicEncoded(Wic.ContainerFormatJpeg))), cancellationToken: Ct);
        Assert.NotNull(tagged.Exif);
        Assert.True(
            tagged.Exif.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x49, 0x49, 0x2A, 0x00])
                || tagged.Exif.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x4D, 0x4D, 0x00, 0x2A]),
            $"EXIF starts {Convert.ToHexString(tagged.Exif.AsSpan(0, Math.Min(8, tagged.Exif.Length)))}"
        );
        Assert.NotNull(tagged.Xmp);
        Assert.Contains(XmpMarker, Encoding.UTF8.GetString(tagged.Xmp), StringComparison.Ordinal);
        Assert.NotNull(tagged.Iptc);
        Assert.Equal([0x1C, 0x02, 0x78], tagged.Iptc.AsSpan(0, 3).ToArray());

        Assert.Equal(3, registry.Identify(Source(Gif(3)), cancellationToken: Ct).FrameCount);
    }

    [Fact]
    public void MetadataPastTheLimit_IsRefused()
    {
        IByteSource tagged = Source(WithBlocks(WicEncoded(Wic.ContainerFormatJpeg)));

        Assert.Throws<ImageLimitExceededException>(() =>
            WicRegistry().Identify(tagged, new DecodeLimits { MaxMetadataBytes = 16 }, cancellationToken: Ct)
        );
    }

    [Fact]
    public void ATiffDirectoryPastTheMetadataLimit_IsLeftOut()
    {
        // A directory that holds nothing but the resolution is no metadata, so this one holds an orientation too.
        IByteSource tiff = Source(WicEncoded(Wic.ContainerFormatTiff, orientation: 6));
        Assert.NotNull(WicRegistry().Identify(tiff, cancellationToken: Ct).Exif);

        Assert.Null(WicRegistry().Identify(tiff, new DecodeLimits { MaxMetadataBytes = 16 }, cancellationToken: Ct).Exif);
    }

    [Fact]
    public void OnlyFrameZero_Decodes()
    {
        byte[] gif = Gif(3);
        using var direct = new BufferSink();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WicGifCodec().Decode(Source(gif), new DecodeRequest { Frame = 1 }, direct, Ct)
        );

        // The registry routes GIF to the portable codec, which decodes every frame; a frame past the count still throws.
        using var routed = new BufferSink();
        ImageInfo info = Registry().Decode(Source(gif), new DecodeRequest { Frame = 1 }, routed, cancellationToken: Ct);
        Assert.Equal(3, info.FrameCount);
        using (PixelBuffer frame = routed.TakeBuffer())
        {
            Assert.Equal(W, frame.Width);
            Assert.Equal(H, frame.Height);
        }
        using var past = new BufferSink();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Registry().Decode(Source(gif), new DecodeRequest { Frame = 3 }, past, cancellationToken: Ct)
        );
    }

    [Fact]
    public void WindowsCodecs_LoseToAPortableCodec()
    {
        byte[] jpeg = WicEncoded(Wic.ContainerFormatJpeg);
        var addedBefore = new FakeCodec("jpeg", CodecCapabilities.Decode, JpegSignature);
        CodecRegistry before = new CodecRegistryBuilder().Add(addedBefore).AddWindowsCodecs().Build();
        var addedAfter = new FakeCodec("jpeg", CodecCapabilities.Decode, JpegSignature);
        CodecRegistry after = new CodecRegistryBuilder().AddWindowsCodecs().Add(addedAfter).Build();

        foreach (var (registry, fake) in new[] { (before, addedBefore), (after, addedAfter) })
        {
            Assert.Same(fake.Format, registry.Detect(Source(jpeg)));
            Assert.Same(fake, registry.Find("jpeg", CodecCapabilities.Decode));
        }

        var portableGif = new FakeCodec("gif", CodecCapabilities.Decode, "GIF8"u8.ToArray());
        CodecRegistryBuilder withGif = new CodecRegistryBuilder().Add(portableGif).AddWindowsCodecs();
        Assert.DoesNotContain(withGif.Codecs, codec => codec is WicGifCodec);

        // GifCodec decodes and encodes, so AddWindowsCodecs skips WicGifCodec on a builder from the default registry.
        CodecRegistryBuilder standardBuilder = CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs();
        Assert.DoesNotContain(standardBuilder.Codecs, codec => codec is WicGifCodec);
        CodecRegistry standard = standardBuilder.Build();
        Assert.IsType<GifCodec>(standard.Find("gif", CodecCapabilities.Decode));
        Assert.IsType<GifCodec>(standard.Find("gif", CodecCapabilities.Encode));
    }

    private static void AssertFormat(ImageInfo info, PixelFormat format, int bitsPerSample)
    {
        Assert.Equal(format, info.PixelFormat);
        Assert.Equal(bitsPerSample, info.BitsPerSample);
    }

    private static byte[] Fixture(string image) =>
        image switch
        {
            "jpeg" => WicEncoded(Wic.ContainerFormatJpeg),
            "tiff8" => WicEncoded(Wic.ContainerFormatTiff),
            "tiff16" => WicEncoded(Wic.ContainerFormatTiff, deep: true),
            "gif" => Gif(1),
            "jpeg-orientation6" => WicEncoded(Wic.ContainerFormatJpeg, orientation: 6),
            _ => throw new ArgumentOutOfRangeException(nameof(image), image, null),
        };

    internal static byte[] WicEncoded(Guid container, bool deep = false, int orientation = 0)
    {
        using var factory = new WicFactory();
        byte[] pixels = deep ? SyntheticImage.Bgra16(W, H, seed: 3) : SyntheticImage.Bgra8(W, H, seed: 3);
        return new WicEncoder(factory).EncodeWithOrientation(
            pixels,
            new SizeI(W, H),
            deep ? TileFormat.Bgra16 : TileFormat.Bgra8,
            container,
            orientation
        );
    }

    // WIC's GIF encoder takes indexed pixels only, so the GIF fixtures come from the portable encoder; detection and
    // the WIC decode read them like any other GIF.
    internal static byte[] Gif(int frames)
    {
        var buffers = new List<PixelBuffer>();
        try
        {
            for (int i = 0; i < frames; i++)
            {
                byte[] pixels = SyntheticImage.Bgra8(W, H, seed: i + 5);
                var buffer = PixelBuffer.Allocate(W, H, PixelFormat.Bgra8);
                for (int y = 0; y < H; y++)
                    pixels.AsSpan(y * W * 4, W * 4).CopyTo(buffer.GetRow(0, y));
                buffers.Add(buffer);
            }
            using var output = new MemoryStream();
            new GifCodec().Encode(buffers.Select(buffer => new EncodeFrame(buffer)), output, new GifEncoderOptions(), Ct);
            return output.ToArray();
        }
        finally
        {
            foreach (PixelBuffer buffer in buffers)
                buffer.Dispose();
        }
    }

    // An APP1 EXIF block, an APP1 XMP packet and an APP13 Photoshop IRB holding one IPTC caption, inserted after SOI and
    // any APP0.
    internal static byte[] WithBlocks(byte[] jpeg)
    {
        int at = 2;
        if (jpeg[2] == 0xFF && jpeg[3] == 0xE0)
            at = 4 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4));

        byte[] tiff =
        [
            0x49,
            0x49,
            0x2A,
            0x00,
            0x08,
            0x00,
            0x00,
            0x00,
            0x01,
            0x00,
            0x12,
            0x01,
            0x03,
            0x00,
            0x01,
            0x00,
            0x00,
            0x00,
            0x01,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
        ];
        byte[] exif = Segment(0xE1, [.. "Exif\0\0"u8, .. tiff]);

        string packet =
            "<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>"
            + "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
            + $"<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmp:CreatorTool=\"{XmpMarker}\"/>"
            + "</rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>";
        byte[] xmp = Segment(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. Encoding.UTF8.GetBytes(packet)]);

        var resourceLength = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(resourceLength, (uint)IptcCaption.Length);
        byte[] pad = IptcCaption.Length % 2 == 0 ? [] : [0];
        byte[] app13 = Segment(
            0xED,
            [.. "Photoshop 3.0\0"u8, .. "8BIM"u8, 0x04, 0x04, 0x00, 0x00, .. resourceLength, .. IptcCaption, .. pad]
        );

        return [.. jpeg.AsSpan(0, at), .. exif, .. xmp, .. app13, .. jpeg.AsSpan(at)];
    }

    // An 8x8 baseline JPEG with four components and an Adobe APP14 marker (no colour transform): CMYK. Every
    // coefficient is zero, coded by one-symbol Huffman tables, so the scan is one zero byte.
    internal static byte[] CmykJpeg()
    {
        byte[] adobe = Segment(0xEE, [.. "Adobe"u8, 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x00]);
        byte[] quant = Segment(0xDB, [0x00, .. Enumerable.Repeat((byte)1, 64)]);
        byte[] frame = Segment(0xC0, [0x08, 0x00, 0x08, 0x00, 0x08, 0x04, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0, 4, 0x11, 0]);
        byte[] oneSymbol = [0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x00];
        byte[] dc = Segment(0xC4, [0x00, .. oneSymbol]);
        byte[] ac = Segment(0xC4, [0x10, .. oneSymbol]);
        byte[] scan = Segment(0xDA, [0x04, 1, 0x00, 2, 0x00, 3, 0x00, 4, 0x00, 0x00, 0x3F, 0x00]);
        return [0xFF, 0xD8, .. adobe, .. quant, .. frame, .. dc, .. ac, .. scan, 0x00, 0xFF, 0xD9];
    }

    private static byte[] Segment(byte marker, byte[] payload)
    {
        var segment = new byte[4 + payload.Length];
        segment[0] = 0xFF;
        segment[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);
        return segment;
    }

    private sealed class FakeCodec(string id, CodecCapabilities capabilities, byte[] signature) : IImageCodec
    {
        public ImageFormatInfo Format { get; } = new(id, id, [], []);

        public CodecCapabilities Capabilities => capabilities;

        public IReadOnlyList<PixelFormat> EncodeFormats => [];

        public MetadataSupport MetadataSupport => MetadataSupport.None;

        public int SniffLength => signature.Length;

        public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith(signature);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }
}
