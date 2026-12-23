using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D9, D10: the codec's surface, its sniff against AVIF's, and its place in the default registry.
public sealed class HeicCodecTests
{
    public static TheoryData<string, string, bool, bool> Brands() =>
        new()
        {
            // major, compatible brands, HEIC claims, AVIF claims
            { "heic", "mif1heic", true, false },
            { "mif1", "mif1heic", true, false },
            { "heix", "mif1", true, false },
            { "heim", "", true, false },
            { "heis", "", true, false },
            { "mif1", "mif1", false, false },
            { "mif1", "hevc", false, false },
            { "hevc", "hevx", false, false },
            { "avif", "mif1heic", false, true },
            { "heic", "mif1avif", true, false },
            { "msf1", "heicavif", true, true },
        };

    [Theory]
    [MemberData(nameof(Brands))]
    public void Sniff_claims_heic_brands_and_leaves_avif_files_to_avif(string major, string compatible, bool heic, bool avif)
    {
        byte[] box = [.. Ftyp(major, compatible), .. new byte[32]];
        Assert.Equal(heic, new HeicCodec().Sniff(box.AsSpan(0, 32)));
        Assert.Equal(avif, new AvifCodec().Sniff(box.AsSpan(0, 32)));
    }

    [Fact]
    public void The_default_registry_resolves_heic_files()
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("single-8bit"));
        var registry = CodecRegistry.CreateDefault();

        Assert.Equal("heic", registry.Detect(ByteSource.FromMemory(file))?.Id);
        Assert.Equal("heic", registry.Identify(ByteSource.FromMemory(file)).FormatId);
        using PixelBuffer buffer = registry.DecodeToBuffer(ByteSource.FromMemory(file));
        Assert.Equal(128, buffer.Width);
        Assert.Equal(96, buffer.Height);
    }

    [Fact]
    public void The_codec_decodes_and_encodes_one_frame()
    {
        var codec = new HeicCodec();
        Assert.Equal(CodecCapabilities.Decode | CodecCapabilities.Encode, codec.Capabilities);
        Assert.Equal(new AvifCodec().EncodeFormats, codec.EncodeFormats);
        Assert.IsNotAssignableFrom<IPushEncodingCodec>(codec);
        Assert.Equal(MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp, codec.MetadataSupport);
        Assert.Equal("heic", codec.Format.Id);
        Assert.Equal(["image/heic", "image/heif"], codec.Format.MimeTypes);
        Assert.Equal([".heic", ".heif", ".hif"], codec.Format.Extensions);
        byte[] file = HeicCorpus.File(HeicCorpus.Row("single-8bit"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            codec.Decode(
                ByteSource.FromMemory(file),
                new DecodeRequest { Frame = 1 },
                new MemoryPixelSink(),
                CancellationToken.None
            )
        );
    }

    // Other options encode as the defaults do, with their metadata.
    [Fact]
    public void The_registry_encodes_a_frame()
    {
        using PixelBuffer frame = Frame(PixelFormat.Rgba8);
        var metadata = new ImageMetadata(Xmp: "<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"u8.ToArray());
        using var output = new MemoryStream();
        using var expected = new MemoryStream();
        CodecRegistry registry = CodecRegistry.CreateDefault();

        registry.Encode("heic", [new EncodeFrame(frame)], output, new EncoderOptions { Metadata = metadata });
        new HeicCodec().Encode(
            [new EncodeFrame(frame)],
            expected,
            new HeicEncoderOptions
            {
                Quality = 50,
                AlphaQuality = 50,
                BitDepth = 8,
                Metadata = metadata,
            },
            CancellationToken.None
        );

        Assert.Equal(expected.ToArray(), output.ToArray());
        ImageInfo info = registry.Identify(ByteSource.FromMemory(output.ToArray()));
        Assert.Equal(
            ("heic", 24, 16, PixelFormat.Rgba8, 8),
            (info.FormatId, info.Width, info.Height, info.PixelFormat, info.BitsPerSample)
        );
        Assert.Equal(metadata.Xmp, info.Xmp);
    }

    // The frame is read before a second one is asked for, so a caller may reuse one buffer for every frame it yields.
    [Fact]
    public void A_buffer_reused_after_its_frame_does_not_change_the_file()
    {
        using PixelBuffer frame = Frame(PixelFormat.Rgb8);
        using PixelBuffer reused = Frame(PixelFormat.Rgb8);
        using var expected = new MemoryStream();
        using var output = new MemoryStream();
        var codec = new HeicCodec();

        IEnumerable<EncodeFrame> Reusing()
        {
            yield return new EncodeFrame(reused);
            for (int y = 0; y < reused.Height; y++)
                reused.GetRow(0, y).Clear();
        }

        codec.Encode([new EncodeFrame(frame)], expected, new HeicEncoderOptions(), CancellationToken.None);
        codec.Encode(Reusing(), output, new HeicEncoderOptions(), CancellationToken.None);

        Assert.Equal(0, reused.GetRow(0, 15)[^1]);
        Assert.Equal(expected.ToArray(), output.ToArray());
    }

    [Fact]
    public void An_encode_takes_exactly_one_frame_of_its_formats()
    {
        using PixelBuffer frame = Frame(PixelFormat.Rgb8);
        using PixelBuffer bgra = Frame(PixelFormat.Bgra8);
        using var output = new MemoryStream();
        var codec = new HeicCodec();

        void Refused(string reason, params EncodeFrame[] frames) =>
            Assert.Contains(
                reason,
                Assert
                    .Throws<ArgumentException>(
                        nameof(frames),
                        () => codec.Encode(frames, output, new HeicEncoderOptions(), CancellationToken.None)
                    )
                    .Message,
                StringComparison.Ordinal
            );

        Refused("no frame");
        Refused("single frame", new EncodeFrame(frame), new EncodeFrame(frame));
        Refused("not Bgr", new EncodeFrame(bgra));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void The_registry_wraps_every_refusal_but_a_second_frames()
    {
        using PixelBuffer frame = Frame(PixelFormat.Rgb8);
        using var output = new MemoryStream();
        CodecRegistry registry = CodecRegistry.CreateDefault();
        var damaged = new EncoderOptions { Metadata = new ImageMetadata(Exif: [1, 2, 3, 4, 5, 6]) };

        var fault = Assert.Throws<CodecFaultException>(() => registry.Encode("heic", [new EncodeFrame(frame)], output, damaged));
        Assert.Contains("TIFF header", Assert.IsType<ArgumentException>(fault.InnerException).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() =>
            registry.Encode("heic", [new EncodeFrame(frame), new EncodeFrame(frame)], output, new EncoderOptions())
        );
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Options_outside_their_range_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>("Quality", () => new HeicEncoderOptions { Quality = 101 });
        Assert.Throws<ArgumentOutOfRangeException>("Quality", () => new HeicEncoderOptions { Quality = -1 });
        Assert.Throws<ArgumentOutOfRangeException>("AlphaQuality", () => new HeicEncoderOptions { AlphaQuality = 101 });
        Assert.Throws<ArgumentOutOfRangeException>("BitDepth", () => new HeicEncoderOptions { BitDepth = 9 });
    }

    [Fact]
    public void A_cancelled_token_stops_the_decode()
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("grid-partial"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new HeicCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), cancelled.Token)
        );
    }

    private static PixelBuffer Frame(PixelFormat format)
    {
        var buffer = PixelBuffer.Allocate(24, 16, format);
        for (int y = 0; y < buffer.Height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int at = 0; at < row.Length; at++)
                row[at] = (byte)((at * 5) + (y * 9));
        }

        return buffer;
    }

    private static byte[] Ftyp(string major, string compatible)
    {
        int size = 16 + compatible.Length;
        byte[] box = new byte[size];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(box, (uint)size);
        "ftyp"u8.CopyTo(box.AsSpan(4));
        System.Text.Encoding.ASCII.GetBytes(major).CopyTo(box, 8);
        System.Text.Encoding.ASCII.GetBytes(compatible).CopyTo(box, 16);
        return box;
    }
}
