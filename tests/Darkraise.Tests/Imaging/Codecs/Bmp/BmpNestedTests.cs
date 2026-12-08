using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.Bmp;

// BI_JPEG (compression 4) and BI_PNG (compression 5) with a bit count of 0: the pixel data is a whole JPEG or PNG
// file, and the header's image size field (file byte 34) is its length.
public sealed class BmpNestedTests
{
    private const int BiJpeg = 4;
    private const int BiPng = 5;
    private const int PayloadOffset = 54;

    private static readonly BmpCodec Codec = new();
    private static readonly PngCodec Png = new();
    private static readonly JpegCodec Jpeg = new();

    // Noise, so the entropy-coded data is most of the file and a cut at 60% of it lands inside the scan.
    private static readonly byte[] JpegPayload = Encode(
        Jpeg,
        new JpegEncoderOptions { Quality = 100, Subsampling = ChromaSubsampling.Y444 },
        Noise(16, 16, PixelFormat.Rgb8, seed: 7)
    );

    private static readonly byte[] PngPixels =
    [
        .. new byte[] { 10, 20, 30, 255, 40, 50, 60, 128, 70, 80, 90, 0 },
        .. new byte[] { 100, 110, 120, 255, 130, 140, 150, 64, 160, 170, 180, 1 },
    ];

    private static readonly byte[] PngPayload = Encode(Png, new PngEncoderOptions(), (PngPixels, 3, 2, PixelFormat.Rgba8));

    private static (byte[] Pixels, int Width, int Height, PixelFormat Format) Noise(
        int width,
        int height,
        PixelFormat format,
        int seed
    )
    {
        var pixels = new byte[format.MinStride(0, width) * height];
        new Random(seed).NextBytes(pixels);
        return (pixels, width, height, format);
    }

    private static byte[] Encode(
        IImageCodec codec,
        EncoderOptions options,
        params (byte[] Pixels, int Width, int Height, PixelFormat Format)[] images
    )
    {
        var buffers = images
            .Select(image =>
                PixelBuffer.Wrap(image.Pixels, image.Width, image.Height, image.Format, image.Format.MinStride(0, image.Width))
            )
            .ToList();
        try
        {
            using var output = new MemoryStream();
            codec.Encode(buffers.Select(buffer => new EncodeFrame(buffer)), output, options, default);
            return output.ToArray();
        }
        finally
        {
            buffers.ForEach(buffer => buffer.Dispose());
        }
    }

    private static byte[] Wrap(int width, int height, int compression, byte[] payload) =>
        BmpFixture.Build(40, width, height, 0, compression, payload);

    private static (ImageInfo Info, MemoryPixelSink Sink) Decode(byte[] file, DecodeRequest? request = null)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), request ?? new DecodeRequest(), sink, default);
        return (info, sink);
    }

    private static ImageInfo Identify(byte[] file) => Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);

    // The payload decoded by its own codec, converted to Bgra8.
    private static (ImageInfo Info, byte[] Bgra) Alone(IImageCodec codec, byte[] payload)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = codec.Decode(ByteSource.FromMemory(payload), new DecodeRequest(), sink, default);
        return (info, ToBgra(sink.Pixels, sink.Size.Width, sink.Size.Height, sink.Header!.Format));
    }

    private static byte[] ToBgra(byte[] pixels, int width, int height, PixelFormat format)
    {
        var bgra = new byte[width * height * 4];
        PixelConverter.ConvertRows(format, pixels, format.MinStride(0, width), PixelFormat.Bgra8, bgra, width * 4, width, height);
        return bgra;
    }

    [Theory]
    [InlineData(BiPng)]
    [InlineData(BiJpeg)]
    public void Png_and_jpeg_payloads_decode_as_their_codecs_do(int compression)
    {
        (IImageCodec payloadCodec, byte[] payload, var size) =
            compression == BiPng ? (Png, PngPayload, new SizeI(3, 2)) : ((IImageCodec)Jpeg, JpegPayload, new SizeI(16, 16));
        byte[] file = Wrap(size.Width, size.Height, compression, payload);
        ImageInfo stored = payloadCodec.Identify(ByteSource.FromMemory(payload), DecodeLimits.Default, default);

        (ImageInfo info, MemoryPixelSink sink) = Decode(file);
        ImageInfo identified = Identify(file);

        Assert.Equal(PixelFormat.Bgra8, sink.Header!.Format);
        Assert.Equal(size, sink.Size);
        Assert.Equal(new RectI(0, 0, size.Width, size.Height), sink.Header.Extent);
        Assert.Equal(size.Height, sink.RowsWritten);
        Assert.Equal(Alone(payloadCodec, payload).Bgra, sink.Pixels);
        foreach (ImageInfo reported in new[] { info, identified })
        {
            Assert.Equal("bmp", reported.FormatId);
            Assert.Equal((size.Width, size.Height), (reported.Width, reported.Height));
            Assert.Equal(PixelFormat.Bgra8, reported.PixelFormat);
            Assert.Equal(stored.BitsPerSample, reported.BitsPerSample);
            Assert.Equal(1, reported.FrameCount);
            Assert.Empty(reported.Warnings);
        }
    }

    [Fact]
    public void A_png_payload_keeps_its_colours_and_alpha()
    {
        MemoryPixelSink sink = Decode(Wrap(3, 2, BiPng, PngPayload)).Sink;

        Assert.Equal(new byte[] { 30, 20, 10, 255 }, sink.Pixel8At(0, 0));
        Assert.Equal(new byte[] { 60, 50, 40, 128 }, sink.Pixel8At(1, 0));
        Assert.Equal(new byte[] { 180, 170, 160, 1 }, sink.Pixel8At(2, 1));
    }

    [Fact]
    public void A_payload_of_another_size_is_malformed()
    {
        byte[] file = Wrap(4, 4, BiPng, PngPayload);
        var sink = new MemoryPixelSink();

        Assert.Throws<MalformedFileException>(() => Identify(file));
        Assert.Throws<MalformedFileException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default)
        );
        Assert.Null(sink.Header);
        Assert.Throws<MalformedFileException>(() => Identify(Wrap(16, 8, BiJpeg, JpegPayload)));
        Assert.Throws<MalformedFileException>(() => Decode(Wrap(16, 8, BiJpeg, JpegPayload)));
    }

    [Theory]
    [InlineData(BiPng, BiJpeg)]
    [InlineData(BiJpeg, BiPng)]
    public void A_payload_of_the_other_format_is_malformed(int declared, int held)
    {
        (byte[] payload, int width, int height) = held == BiPng ? (PngPayload, 3, 2) : (JpegPayload, 16, 16);
        byte[] file = Wrap(width, height, declared, payload);

        Assert.Throws<MalformedFileException>(() => Identify(file));
        Assert.Throws<MalformedFileException>(() => Decode(file));
    }

    [Fact]
    public void An_empty_payload_is_malformed()
    {
        Assert.Throws<MalformedFileException>(() => Identify(Wrap(3, 2, BiPng, [])));
        Assert.Throws<MalformedFileException>(() => Decode(Wrap(16, 16, BiJpeg, [])));
    }

    [Fact]
    public void A_top_down_payload_is_malformed()
    {
        Assert.Throws<MalformedFileException>(() => Identify(Wrap(3, -2, BiPng, PngPayload)));
        Assert.Throws<MalformedFileException>(() => Decode(Wrap(16, -16, BiJpeg, JpegPayload)));
    }

    [Fact]
    public void The_payload_ends_where_the_image_size_says()
    {
        // The bytes after the payload are another file's: read as part of the PNG they would be a chunk that fails
        // its CRC.
        byte[] file = [.. Wrap(3, 2, BiPng, PngPayload), .. JpegPayload];
        using var source = new RecordingByteSource(ByteSource.FromMemory(file));
        var sink = new MemoryPixelSink();

        Codec.Decode(source, new DecodeRequest(), sink, default);

        Assert.Equal(Alone(Png, PngPayload).Bgra, sink.Pixels);
        Assert.All(
            source.Reads.Skip(1),
            read =>
                Assert.True(
                    read.Offset >= PayloadOffset && read.Offset + read.Count <= PayloadOffset + PngPayload.Length,
                    $"{read}"
                )
        );
    }

    [Fact]
    public void An_image_size_of_zero_or_past_the_end_takes_the_rest_of_the_file()
    {
        byte[] file = Wrap(3, 2, BiPng, PngPayload);
        byte[] expected = Alone(Png, PngPayload).Bgra;

        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(34), 0);
        Assert.Equal(expected, Decode(file).Sink.Pixels);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(34), uint.MaxValue);
        Assert.Equal(expected, Decode(file).Sink.Pixels);
    }

    [Fact]
    public void The_request_does_not_reach_the_payload()
    {
        byte[] file = Wrap(16, 16, BiJpeg, JpegPayload);
        byte[] full = Decode(file).Sink.Pixels;
        var scaled = new MemoryPixelSink();
        Jpeg.Decode(ByteSource.FromMemory(JpegPayload), new DecodeRequest { TargetSize = new SizeI(8, 8) }, scaled, default);
        Assert.Equal(new SizeI(8, 8), scaled.Size);

        MemoryPixelSink sink = Decode(file, new DecodeRequest { TargetSize = new SizeI(8, 8) }).Sink;
        using PixelBuffer region = ((IImageCodec)Codec).DecodeRegion(
            ByteSource.FromMemory(file),
            0,
            new RectI(2, 2, 4, 4),
            DecodeLimits.Default,
            default
        );

        Assert.Equal(new SizeI(16, 16), sink.Size);
        Assert.Equal(full, sink.Pixels);
        Assert.Equal((4, 4, PixelFormat.Bgra8), (region.Width, region.Height, region.Format));
        for (int y = 0; y < 4; y++)
            Assert.Equal(full.AsSpan((((y + 2) * 16) + 2) * 4, 16).ToArray(), region.GetRow(0, y)[..16].ToArray());
    }

    [Fact]
    public void A_cut_jpeg_payload_passes_its_warning_through()
    {
        byte[] cut = JpegPayload[..(JpegPayload.Length * 6 / 10)];
        (ImageInfo alone, byte[] expected) = Alone(Jpeg, cut);
        string[] codes = [.. alone.Warnings.Select(warning => warning.Code)];
        Assert.Contains("jpeg.truncated", codes);
        byte[] file = Wrap(16, 16, BiJpeg, cut);

        (ImageInfo info, MemoryPixelSink sink) = Decode(file);

        Assert.Equal(codes, info.Warnings.Select(warning => warning.Code));
        Assert.Equal(alone.Warnings, info.Warnings);
        Assert.Equal(expected, sink.Pixels);
        Assert.Empty(Identify(file).Warnings);
    }

    [Fact]
    public void Identify_and_Decode_agree_on_a_warning_the_payloads_Identify_gives()
    {
        byte[] payload = Encode(
            Png,
            new PngEncoderOptions(),
            Noise(4, 4, PixelFormat.Rgba8, seed: 1),
            Noise(4, 4, PixelFormat.Rgba8, seed: 2)
        );
        // A frame control chunk that fails its CRC: PngCodec ignores the animation and says so from Identify too.
        payload[payload.AsSpan().IndexOf("fcTL"u8) + 4] ^= 0xFF;
        ImageInfo alone = Png.Identify(ByteSource.FromMemory(payload), DecodeLimits.Default, default);
        Assert.Single(alone.Warnings);
        byte[] file = Wrap(4, 4, BiPng, payload);

        Assert.Equal(alone.Warnings, Identify(file).Warnings);
        Assert.Equal(alone.Warnings, Decode(file).Info.Warnings);
    }

    [Fact]
    public void A_cut_png_payload_is_refused_as_PngCodec_refuses_it()
    {
        byte[] cut = PngPayload[..(PngPayload.Length * 6 / 10)];
        Exception alone = Assert.ThrowsAny<Exception>(() => Alone(Png, cut));

        Exception nested = Assert.ThrowsAny<Exception>(() => Decode(Wrap(3, 2, BiPng, cut)));

        Assert.IsType<MalformedFileException>(alone);
        Assert.IsType(alone.GetType(), nested);
        Assert.Equal(alone.Message, nested.Message);
    }

    [Fact]
    public void Payload_pixels_are_charged_once()
    {
        byte[] file = Wrap(16, 16, BiJpeg, JpegPayload);
        var refused = new MemoryPixelSink();

        MemoryPixelSink sink = Decode(
            file,
            new DecodeRequest { Limits = DecodeLimits.Default with { MaxDecompressedBytes = 1024 } }
        ).Sink;

        Assert.Equal(16, sink.RowsWritten);
        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Decode(
                ByteSource.FromMemory(file),
                new DecodeRequest { Limits = DecodeLimits.Default with { MaxDecompressedBytes = 1023 } },
                refused,
                default
            )
        );
        Assert.Null(refused.Header);
    }

    [Fact]
    public void The_payload_is_decoded_under_the_callers_limits()
    {
        var limits = DecodeLimits.Default with { MaxWidth = 15 };

        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Identify(ByteSource.FromMemory(Wrap(16, 16, BiJpeg, JpegPayload)), limits, default)
        );
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode(Wrap(16, 16, BiJpeg, JpegPayload), new DecodeRequest { Limits = limits })
        );
    }

    [Fact]
    public void An_animated_png_payload_gives_frame_zero()
    {
        var first = Noise(4, 4, PixelFormat.Rgba8, seed: 1);
        var second = Noise(4, 4, PixelFormat.Rgba8, seed: 2);
        byte[] payload = Encode(Png, new PngEncoderOptions(), first, second);
        Assert.Equal(2, Png.Identify(ByteSource.FromMemory(payload), DecodeLimits.Default, default).FrameCount);
        byte[] file = Wrap(4, 4, BiPng, payload);

        (ImageInfo info, MemoryPixelSink sink) = Decode(file);
        ImageInfo identified = Identify(file);

        Assert.Equal(1, info.FrameCount);
        Assert.Null(info.Animation);
        Assert.Equal(1, identified.FrameCount);
        Assert.Null(identified.Animation);
        Assert.Equal(ToBgra(first.Pixels, 4, 4, PixelFormat.Rgba8), sink.Pixels);
    }

    [Fact]
    public void A_payloads_metadata_and_orientation_are_not_reported()
    {
        byte[] profile = [.. Enumerable.Range(0, 200).Select(i => (byte)i)];
        // A big-endian TIFF with one entry, orientation (0x0112). The encoder writes upright pixels and stamps 1, so
        // the stored value is set to 6 in the encoded file.
        byte[] exif = [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0];
        var options = new JpegEncoderOptions { Metadata = new ImageMetadata(IccProfile: profile, Exif: exif) };
        byte[] payload = Encode(Jpeg, options, Noise(16, 16, PixelFormat.Rgb8, seed: 3));
        int block = payload.AsSpan().IndexOf(exif);
        Assert.True(block > 0);
        payload[block + 19] = 6;
        ImageInfo stored = Jpeg.Identify(ByteSource.FromMemory(payload), DecodeLimits.Default, default);
        Assert.Equal(6, stored.Orientation);
        Assert.Equal(profile, stored.IccProfile);
        byte[] file = Wrap(16, 16, BiJpeg, payload);

        (ImageInfo info, MemoryPixelSink sink) = Decode(file);

        foreach (ImageInfo reported in new[] { info, Identify(file) })
        {
            Assert.Equal(1, reported.Orientation);
            Assert.Null(reported.IccProfile);
            Assert.Null(reported.Exif);
            Assert.Null(reported.Xmp);
            Assert.Null(reported.Iptc);
        }
        Assert.Equal(1, sink.Header!.Orientation);
        Assert.Null(sink.Header.IccProfile);
        Assert.Equal(Alone(Jpeg, payload).Bgra, sink.Pixels);
    }

    private static ImageHeader Header(int width, int height, PixelFormat format) =>
        new(new SizeI(width, height), format, 1, null, new RectI(0, 0, width, height));

    [Fact]
    public void The_payload_sink_converts_in_bands_of_at_most_256_rows()
    {
        var image = Noise(3, 600, PixelFormat.Rgb8, seed: 4);
        var sink = new MemoryPixelSink();
        var payload = new BmpCodec.PayloadSink(sink, Header(3, 600, PixelFormat.Bgra8));

        payload.Begin(Header(3, 600, PixelFormat.Rgb8) with { Orientation = 6, IccProfile = [1, 2, 3] });
        payload.WriteRows(0, 0, 600, image.Pixels, 9);

        Assert.Equal(Header(3, 600, PixelFormat.Bgra8), sink.Header);
        Assert.Equal(600, sink.RowsWritten);
        Assert.Equal(256, sink.LargestWrite);
        Assert.Equal(ToBgra(image.Pixels, 3, 600, PixelFormat.Rgb8), sink.Pixels);
    }

    [Fact]
    public void The_payload_sink_asks_for_Bgra8_and_passes_it_through()
    {
        var image = Noise(3, 2, PixelFormat.Bgra8, seed: 5);
        var sink = new MemoryPixelSink();
        var payload = new BmpCodec.PayloadSink(sink, Header(3, 2, PixelFormat.Bgra8));

        Assert.Equal(PixelFormat.Bgra8, payload.ChooseFormat(PixelFormat.Rgba8, [PixelFormat.Rgba8, PixelFormat.Bgra8]));
        Assert.Equal(PixelFormat.Rgba16, payload.ChooseFormat(PixelFormat.Rgba16, [PixelFormat.Rgba16, PixelFormat.Bgra16]));
        payload.Begin(Header(3, 2, PixelFormat.Bgra8));
        payload.WriteRows(0, 0, 2, image.Pixels, 12);

        Assert.Equal(image.Pixels, sink.Pixels);
    }

    [Fact]
    public void The_payload_sink_refuses_another_size_and_a_format_it_cannot_convert()
    {
        var sink = new MemoryPixelSink();
        var payload = new BmpCodec.PayloadSink(sink, Header(3, 2, PixelFormat.Bgra8));

        Assert.Throws<MalformedFileException>(() => payload.Begin(Header(3, 3, PixelFormat.Rgb8)));
        Assert.Throws<MalformedFileException>(() =>
            payload.Begin(Header(3, 3, PixelFormat.Rgb8) with { Extent = new RectI(0, 0, 3, 2) })
        );
        Assert.Throws<MalformedFileException>(() =>
            payload.Begin(Header(3, 2, PixelFormat.Rgb8) with { Extent = new RectI(0, 0, 3, 1) })
        );
        Assert.Throws<UnsupportedFormatException>(() => payload.Begin(Header(3, 2, PixelFormat.YCbCr420Planar8)));
        Assert.Null(sink.Header);
    }

    [Fact]
    public void Identify_reads_the_head_the_profile_and_the_payload()
    {
        byte[] rows = BmpFixture.Rows(100, 100, 24, (x, y) => (uint)((x * 2) + (y << 8)));
        using var plain = new RecordingByteSource(ByteSource.FromMemory(BmpFixture.Build(40, 100, 100, 24, 0, rows)));
        Codec.Identify(plain, DecodeLimits.Default, default);
        Assert.NotEmpty(plain.Reads);
        Assert.All(plain.Reads, read => Assert.True(read.Offset + read.Count <= 2048, $"{read}"));

        byte[] withProfile = [.. BmpFixture.Build(124, 100, 100, 24, 0, rows), .. new byte[3000]];
        long profileAt = withProfile.Length - 3000;
        BinaryPrimitives.WriteUInt32LittleEndian(withProfile.AsSpan(14 + 56), 0x4D424544);
        BinaryPrimitives.WriteUInt32LittleEndian(withProfile.AsSpan(14 + 112), (uint)(profileAt - 14));
        BinaryPrimitives.WriteUInt32LittleEndian(withProfile.AsSpan(14 + 116), 3000);
        using var profiled = new RecordingByteSource(ByteSource.FromMemory(withProfile));
        Assert.Equal(3000, Codec.Identify(profiled, DecodeLimits.Default, default).IccProfile!.Length);
        Assert.Equal((profileAt, 3000), Assert.Single(profiled.Reads, read => read.Offset + read.Count > 2048));

        using var payloadAlone = new RecordingByteSource(ByteSource.FromMemory(PngPayload));
        Png.Identify(payloadAlone, DecodeLimits.Default, default);
        (long, int)[] expected =
        [
            .. payloadAlone
                .Reads.Where(read => read.Offset < PngPayload.Length)
                .Select(read => (read.Offset + PayloadOffset, (int)Math.Min(read.Count, PngPayload.Length - read.Offset))),
        ];
        Assert.NotEmpty(expected);
        using var nested = new RecordingByteSource(ByteSource.FromMemory(Wrap(3, 2, BiPng, PngPayload)));
        Codec.Identify(nested, DecodeLimits.Default, default);
        Assert.Equal(0L, nested.Reads[0].Offset);
        Assert.True(nested.Reads[0].Count <= 2048);
        Assert.Equal(expected, nested.Reads.Skip(1));
    }
}
