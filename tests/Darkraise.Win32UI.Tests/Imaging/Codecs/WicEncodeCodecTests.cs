using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Imaging.Codecs;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class WicEncodeCodecTests
{
    private const int W = 37;
    private const int H = 29;
    private const string XmpMarker = "darkraise-wic-encode-test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // WIC writes no PackBits (Tiff_PackBitsIsRefused).
    public static TheoryData<bool, TiffCompression> TiffCases()
    {
        var data = new TheoryData<bool, TiffCompression>();
        foreach (bool deep in new[] { false, true })
        foreach (TiffCompression compression in Enum.GetValues<TiffCompression>())
            if (compression != TiffCompression.PackBits)
                data.Add(deep, compression);
        return data;
    }

    [Theory]
    [MemberData(nameof(TiffCases))]
    public void Tiff_RoundTripsBitExactly(bool deep, TiffCompression compression)
    {
        PixelFormat format = deep ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        byte[] source = deep ? SyntheticImage.Bgra16(W, H, seed: 9) : SyntheticImage.Bgra8(W, H, seed: 9);
        var codec = new WicTiffCodec();
        byte[] tiff = Encode(codec, source, format, new TiffEncoderOptions { Compression = compression });

        using var buffer = new BufferSink();
        codec.Decode(ByteSource.FromMemory(tiff), new DecodeRequest(), new ConvertingSink(buffer, format), Ct);
        using PixelBuffer decoded = buffer.TakeBuffer();

        Assert.Equal(format, decoded.Format);
        Assert.Equal(source, Packed(decoded));
    }

    [Theory]
    [MemberData(nameof(TiffCases))]
    public void Tiff_WithMetadata_RoundTripsBitExactly(bool deep, TiffCompression compression)
    {
        PixelFormat format = deep ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        byte[] source = deep ? SyntheticImage.Bgra16(W, H, seed: 9) : SyntheticImage.Bgra8(W, H, seed: 9);
        byte[] exif = HandBuiltTiff.Build(
            little: false,
            [
                HandBuiltTiff.Ascii(ExifTags.Make, "Darkraise"),
                HandBuiltTiff.Short(ExifTags.Orientation, 6),
                HandBuiltTiff.Pointer(ExifTags.ExifIfd, HandBuiltTiff.Rational(ExifTags.ExposureTime, 1, 250)),
            ]
        );
        byte[] xmp = Encoding.UTF8.GetBytes(
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + $"<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmp:CreatorTool=\"{XmpMarker}\"/>"
                + "</rdf:RDF></x:xmpmeta>"
        );
        byte[] iim = [0x1C, 0x02, 0x78, 0x00, 0x11, .. "darkraise caption"u8];
        var codec = new WicTiffCodec();
        byte[] tiff = Encode(
            codec,
            source,
            format,
            new TiffEncoderOptions { Compression = compression, Metadata = new ImageMetadata(Exif: exif, Xmp: xmp, Iptc: iim) }
        );

        using var buffer = new BufferSink();
        ImageInfo decodedInfo = codec.Decode(
            ByteSource.FromMemory(tiff),
            new DecodeRequest(),
            new ConvertingSink(buffer, format),
            Ct
        );
        using PixelBuffer decoded = buffer.TakeBuffer();

        Assert.Equal(format, decoded.Format);
        Assert.Equal(source, Packed(decoded));
        ImageInfo identified = codec.Identify(ByteSource.FromMemory(tiff), DecodeLimits.Default, Ct);
        foreach (ImageInfo info in new[] { identified, decodedInfo })
        {
            Assert.Equal(1, info.Orientation);
            Assert.Equal(xmp, info.Xmp);
            Assert.Equal(iim, info.Iptc);
            ExifData written = MetadataReader.Parse(new ImageMetadata(Exif: Assert.IsType<byte[]>(info.Exif))).Exif!;
            Assert.True(written.Ifd0.Find(ExifTags.Make)!.TryGetAscii(out string make));
            Assert.Equal("Darkraise", make);
            Assert.True(written.Ifd0.Find(ExifTags.Orientation)!.TryGetUInt16s(out ushort[] orientation));
            Assert.Equal([1], orientation);
            Assert.True(written.ExifIfd!.Find(ExifTags.ExposureTime)!.TryGetRationals(out var exposure));
            Assert.Equal([(1u, 250u)], exposure);
        }
    }

    // Its compression property has no PackBits value, and the encoder would write the strips uncompressed.
    [Fact]
    public void Tiff_PackBitsIsRefused()
    {
        using var buffer = PixelBuffer.Wrap(SyntheticImage.Bgra8(W, H, seed: 9), W, H, PixelFormat.Bgra8, W * 4);
        using var output = new MemoryStream();
        var refused = Assert.Throws<ArgumentException>(() =>
            new WicTiffCodec().Encode(
                [new EncodeFrame(buffer)],
                output,
                new TiffEncoderOptions { Compression = TiffCompression.PackBits },
                Ct
            )
        );
        Assert.Contains("PackBits", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Jpeg_EncodesWithQualityAndSubsampling()
    {
        var codec = new WicJpegCodec();
        byte[] busy = SyntheticImage.Bgra8(W, H, seed: 13);
        byte[] high = Encode(codec, busy, PixelFormat.Bgra8, new JpegEncoderOptions { Quality = 95 });
        byte[] low = Encode(codec, busy, PixelFormat.Bgra8, new JpegEncoderOptions { Quality = 20 });
        Assert.True(high.Length > low.Length, $"quality 95 wrote {high.Length} bytes, quality 20 {low.Length}");

        byte[] smooth = SyntheticImage.Gradient(W, H);
        byte[] jpeg = Encode(
            codec,
            smooth,
            PixelFormat.Bgra8,
            new JpegEncoderOptions { Quality = 90, Subsampling = ChromaSubsampling.Y444 }
        );
        byte[] decoded = Decode(codec, jpeg);
        int worst = 0;
        long total = 0;
        for (int i = 0; i < smooth.Length; i += 4)
        {
            for (int c = 0; c < 3; c++)
            {
                int delta = Math.Abs(smooth[i + c] - decoded[i + c]);
                worst = Math.Max(worst, delta);
                total += delta;
            }
        }
        Assert.True(worst <= 32 && total <= 3L * W * H * 3, $"worst channel error {worst}, total {total}");

        byte[] translucent = SyntheticImage.BgraWithAlpha(W, H);
        byte[] opaque = Decode(codec, Encode(codec, translucent, PixelFormat.Bgra8, new EncoderOptions()));
        for (int i = 3; i < opaque.Length; i += 4)
            Assert.Equal(255, opaque[i]);

        var rgba = new byte[W * H * 4];
        var refused = Assert.Throws<ArgumentException>(() => Encode(codec, rgba, PixelFormat.Rgba8, new EncoderOptions()));
        Assert.Contains("Bgra8", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("jpeg")]
    [InlineData("tiff")]
    public void Metadata_IsWrittenAndOrientationReplaced(string formatId)
    {
        WicCodec codec = formatId == "jpeg" ? new WicJpegCodec() : new WicTiffCodec();
        Assert.Equal(MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc, codec.MetadataSupport);

        byte[] exif =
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
            0x06,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
        ];
        byte[] xmp = Encoding.UTF8.GetBytes(
            "<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>"
                + "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + $"<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmp:CreatorTool=\"{XmpMarker}\"/>"
                + "</rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>"
        );
        byte[] iim = [0x1C, 0x02, 0x78, 0x00, 0x11, .. "darkraise caption"u8];
        var options = new EncoderOptions { Metadata = new ImageMetadata(Exif: exif, Xmp: xmp, Iptc: iim) };

        byte[] file = Encode(codec, SyntheticImage.Bgra8(W, H, seed: 4), PixelFormat.Bgra8, options);
        ImageInfo info = codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);

        Assert.NotNull(info.Exif);
        Assert.Equal(1, ExifOrientation(info.Exif));
        Assert.Equal(1, info.Orientation);
        Assert.NotNull(info.Xmp);
        Assert.Contains(XmpMarker, Encoding.UTF8.GetString(info.Xmp), StringComparison.Ordinal);
        Assert.Equal(iim, info.Iptc);
    }

    [Fact]
    public void WindowsEncoders_LoseToAPortableCodec()
    {
        var addedBefore = new EncodingFake();
        CodecRegistry before = new CodecRegistryBuilder().Add(addedBefore).AddWindowsCodecs().Build();
        var addedAfter = new EncodingFake();
        CodecRegistry after = new CodecRegistryBuilder().AddWindowsCodecs().Add(addedAfter).Build();

        Assert.Same(addedBefore, before.Find("jpeg", CodecCapabilities.Encode));
        Assert.Same(addedAfter, after.Find("jpeg", CodecCapabilities.Encode));
        Assert.IsType<WicJpegCodec>(new CodecRegistryBuilder().AddWindowsCodecs().Build().Find("jpeg", CodecCapabilities.Encode));
    }

    [Fact]
    public void StoreQuery_ReportsHeifAvifAndJxl()
    {
        IReadOnlyList<WindowsCodecStatus> rows = WindowsCodecStore.Query();

        Assert.Equal(["heif", "avif", "jxl"], rows.Select(row => row.FormatId));
        Assert.Equal(["9NMZLZ57R3T7", "9MVZQVXJBQ9V", ""], rows.Select(row => row.StoreProductId));
        Assert.False(rows[2].Installed);
        Assert.Equal(rows[0].Installed, rows[1].Installed);
    }

    private static byte[] Encode(WicCodec codec, byte[] pixels, PixelFormat format, EncoderOptions options)
    {
        using var buffer = PixelBuffer.Allocate(W, H, format);
        int rowBytes = format.MinStride(0, W);
        for (int y = 0; y < H; y++)
            pixels.AsSpan(y * rowBytes, rowBytes).CopyTo(buffer.GetRow(0, y));
        using var output = new MemoryStream();
        codec.Encode([new EncodeFrame(buffer)], output, options, Ct);
        return output.ToArray();
    }

    private static byte[] Decode(WicCodec codec, byte[] file)
    {
        using var sink = new BufferSink();
        codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, Ct);
        using PixelBuffer decoded = sink.TakeBuffer();
        return Packed(decoded);
    }

    private static byte[] Packed(PixelBuffer buffer)
    {
        int rowBytes = buffer.Format.MinStride(0, buffer.Width);
        var packed = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(packed.AsSpan(y * rowBytes));
        return packed;
    }

    // Tag 0x0112 in IFD0 of a TIFF-structured EXIF block, or null.
    private static int? ExifOrientation(byte[] exif)
    {
        bool little = exif[0] == 0x49;
        ushort U16(int at) =>
            little
                ? BinaryPrimitives.ReadUInt16LittleEndian(exif.AsSpan(at))
                : BinaryPrimitives.ReadUInt16BigEndian(exif.AsSpan(at));
        int ifd = (int)(
            little
                ? BinaryPrimitives.ReadUInt32LittleEndian(exif.AsSpan(4))
                : BinaryPrimitives.ReadUInt32BigEndian(exif.AsSpan(4))
        );
        int count = U16(ifd);
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + (i * 12);
            if (U16(entry) == 0x0112)
                return U16(entry + 8);
        }
        return null;
    }

    private sealed class EncodingFake : IImageCodec
    {
        public ImageFormatInfo Format { get; } = new("jpeg", "fake", [], []);

        public CodecCapabilities Capabilities => CodecCapabilities.Encode;

        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8];

        public MetadataSupport MetadataSupport => MetadataSupport.None;

        public int SniffLength => 0;

        public bool Sniff(ReadOnlySpan<byte> header) => false;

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
        ) { }
    }
}
