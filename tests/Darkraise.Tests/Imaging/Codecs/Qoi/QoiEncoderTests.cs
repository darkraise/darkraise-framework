using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using AlphaMode = Darkraise.Imaging.Pixels.AlphaMode;
using ChannelOrder = Darkraise.Imaging.Pixels.ChannelOrder;
using ColorModel = Darkraise.Imaging.Pixels.ColorModel;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using SampleType = Darkraise.Imaging.Pixels.SampleType;

namespace Darkraise.Imaging.Tests.Codecs.Qoi;

// QOI encoding. Expected chunks are worked out by hand from qoi.h's order of choice: a run of the pixel before, the
// index entry (red x 3 + green x 5 + blue x 7 + alpha x 11) mod 64 when it holds the pixel, a difference of -2 to 1 a
// colour, a green difference of -32 to 31 with red and blue within -8 to 7 of it, then the colour, and the colour
// with its alpha where the alpha changes. The pixel before the first is (0, 0, 0, 255) and the index starts zeroed.
public sealed class QoiEncoderTests
{
    private static readonly QoiCodec Codec = new();

    private static readonly PixelFormat Premultiplied = new(
        ColorModel.Rgb,
        SampleType.UInt8,
        AlphaMode.Premultiplied,
        ChannelOrder.Rgb
    );

    private static EncodeFrame Frame(byte[] pixels, int width, int height, PixelFormat format) =>
        new(PixelBuffer.Wrap(pixels, width, height, format, format.MinStride(0, width)));

    private static byte[] Encode(IEnumerable<EncodeFrame> frames, EncoderOptions? options = null, CancellationToken ct = default)
    {
        using var output = new MemoryStream();
        Codec.Encode(frames, output, options ?? new QoiEncoderOptions(), ct);
        return output.ToArray();
    }

    private static PixelFormat FormatOf(string name) =>
        name switch
        {
            "rgb8" => PixelFormat.Rgb8,
            "rgba8" => PixelFormat.Rgba8,
            "bgra8" => PixelFormat.Bgra8,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    // Pixels that take every kind of chunk: new colours, repeats, small and medium steps from the pixel before, and
    // earlier pixels again.
    private static byte[] Noise(int width, int height, int channels)
    {
        var pixels = new byte[width * height * channels];
        uint state = (uint)((width * 31) + height);
        uint Next() => (state = (state * 1664525) + 1013904223) >> 16;
        for (int at = 0; at < pixels.Length; at += channels)
        {
            Span<byte> pixel = pixels.AsSpan(at, channels);
            uint kind = at == 0 ? 0 : Next() % 5;
            if (kind == 0)
            {
                foreach (ref byte sample in pixel)
                    sample = (byte)Next();
                continue;
            }

            int from = kind == 4 ? (int)(Next() % (uint)(at / channels)) * channels : at - channels;
            pixels.AsSpan(from, channels).CopyTo(pixel);
            if (kind == 2)
            {
                for (int k = 0; k < 3; k++)
                    pixel[k] += (byte)((int)(Next() % 4) - 2);
            }
            else if (kind == 3)
            {
                int green = (int)(Next() % 64) - 32;
                pixel[0] += (byte)(green + (int)(Next() % 16) - 8);
                pixel[1] += (byte)green;
                pixel[2] += (byte)(green + (int)(Next() % 16) - 8);
            }
        }
        return pixels;
    }

    private static byte[] Swapped(byte[] pixels)
    {
        byte[] swapped = [.. pixels];
        for (int k = 0; k < swapped.Length; k += 4)
            (swapped[k], swapped[k + 2]) = (swapped[k + 2], swapped[k]);
        return swapped;
    }

    // The file decodes without a warning to the frame's pixels; a Bgra8 frame comes back as Rgba8.
    private static void DecodesBack(byte[] file, byte[] pixels, PixelFormat format, int width, int height)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);

        Assert.Empty(info.Warnings);
        Assert.Equal((width, height), (info.Width, info.Height));
        Assert.Equal(format == PixelFormat.Rgb8 ? PixelFormat.Rgb8 : PixelFormat.Rgba8, info.PixelFormat);
        Assert.Equal(format == PixelFormat.Bgra8 ? Swapped(pixels) : pixels, sink.Pixels);
    }

    [Fact]
    public void The_chunks_are_the_ones_qoi_h_chooses()
    {
        byte[] pixels =
        [
            .. new byte[] { 16, 32, 48, 255 },
            .. new byte[] { 1, 2, 3, 128 },
            .. new byte[] { 2, 2, 2, 128 },
            .. new byte[] { 6, 7, 9, 128 },
            .. new byte[] { 6, 7, 9, 128 },
            .. new byte[] { 6, 7, 9, 128 },
            .. new byte[] { 16, 32, 48, 255 },
            .. new byte[] { 1, 2, 3, 128 },
        ];

        byte[] file = Encode([Frame(pixels, 8, 1, PixelFormat.Rgba8)]);

        // The colour (index 21), the colour with its alpha (index 34), the difference (1, 0, -1), the green
        // difference 5 with red at -1 and blue at 2 from it, a run of 2, then the entries 21 and 34.
        byte[] chunks = [0xFE, 0x10, 0x20, 0x30, 0xFF, 0x01, 0x02, 0x03, 0x80, 0x79, 0xA5, 0x7A, 0xC1, 0x15, 0x22];
        Assert.Equal(37, file.Length);
        Assert.Equal(QoiFiles.File(8, 1, 4, chunks), file);
    }

    [Fact]
    public void Runs_split_at_62_pixels()
    {
        var pixels = new byte[200 * 4];
        for (int k = 0; k < pixels.Length; k += 4)
            new byte[] { 9, 9, 9, 255 }.CopyTo(pixels, k);

        byte[] file = Encode([Frame(pixels, 200, 1, PixelFormat.Rgba8)]);

        // The green difference 9 with red and blue at it, then 62, 62, 62 and 13 copies.
        Assert.Equal(QoiFiles.File(200, 1, 4, 0xA9, 0x88, 0xFD, 0xFD, 0xFD, 0xCC), file);
    }

    [Theory]
    [InlineData("run-from-the-start")]
    [InlineData("transparent-black-is-in-the-index")]
    [InlineData("differences-wrap")]
    [InlineData("difference-limits")]
    [InlineData("green-difference-limits")]
    [InlineData("alpha-change")]
    public void Small_frames_are_these_chunks(string name)
    {
        (int Channels, byte[] Pixels, byte[] Chunks) c = name switch
        {
            // The pixel before the first is opaque black, so opaque black pixels at the start are a run.
            "run-from-the-start" => (4, new byte[] { 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255 }, new byte[] { 0xC2 }),
            // Every index entry starts as (0, 0, 0, 0), and that pixel's entry is 0.
            "transparent-black-is-in-the-index" => (4, new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 }, new byte[] { 0x00, 0xC0 }),
            // 0 to 255 is the difference -1 and 255 to 0 the difference 1.
            "differences-wrap" => (3, new byte[] { 255, 255, 255, 0, 0, 0 }, new byte[] { 0x55, 0x7F }),
            // (-2, 1, -2) is a difference; (2, 0, 0) is not, and is a green difference of 0 with red at 2.
            "difference-limits" => (3, new byte[] { 254, 1, 254, 0, 1, 254 }, new byte[] { 0x4C, 0xA0, 0xA8 }),
            // Green -32 with red at -8 and blue at 7 from it; green 32 is a colour.
            "green-difference-limits" => (
                3,
                new byte[] { 216, 224, 231, 248, 0, 7 },
                new byte[] { 0x80, 0x0F, 0xFE, 0xF8, 0x00, 0x07 }
            ),
            // A new alpha stores the colour with it; the pixel after it differs by (1, 0, 0).
            "alpha-change" => (4, new byte[] { 0, 0, 0, 254, 1, 0, 0, 254 }, new byte[] { 0xFF, 0x00, 0x00, 0x00, 0xFE, 0x7A }),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        int width = c.Pixels.Length / c.Channels;
        PixelFormat format = c.Channels == 4 ? PixelFormat.Rgba8 : PixelFormat.Rgb8;

        byte[] file = Encode([Frame(c.Pixels, width, 1, format)]);

        Assert.Equal(QoiFiles.File(width, 1, c.Channels, c.Chunks), file);
        DecodesBack(file, c.Pixels, format, width, 1);
    }

    [Theory]
    [InlineData("rgb8")]
    [InlineData("bgra8")]
    [InlineData("linear")]
    [InlineData("other-options")]
    public void Formats_and_options_set_the_header(string name)
    {
        byte[] rgba = Noise(7, 3, 4);
        byte[] twin = Encode([Frame(rgba, 7, 3, PixelFormat.Rgba8)]);
        Assert.Equal(QoiFiles.Header(7, 3, channels: 4, colourspace: 0), twin[..QoiFiles.HeaderBytes]);

        switch (name)
        {
            case "rgb8":
                byte[] rgb = Noise(7, 3, 3);
                byte[] file = Encode([Frame(rgb, 7, 3, PixelFormat.Rgb8)]);
                Assert.Equal(QoiFiles.Header(7, 3, channels: 3, colourspace: 0), file[..QoiFiles.HeaderBytes]);
                break;
            case "bgra8":
                Assert.Equal(twin, Encode([Frame(Swapped(rgba), 7, 3, PixelFormat.Bgra8)]));
                break;
            case "linear":
                byte[] linear = Encode([Frame(rgba, 7, 3, PixelFormat.Rgba8)], new QoiEncoderOptions { LinearColorspace = true });
                Assert.Equal(QoiFiles.Header(7, 3, channels: 4, colourspace: 1), linear[..QoiFiles.HeaderBytes]);
                Assert.Equal(twin[QoiFiles.HeaderBytes..], linear[QoiFiles.HeaderBytes..]);
                break;
            case "other-options":
                Assert.Equal(twin, Encode([Frame(rgba, 7, 3, PixelFormat.Rgba8)], new EncoderOptions()));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }

    [Theory]
    [InlineData(1, 1, "rgb8")]
    [InlineData(1, 1, "rgba8")]
    [InlineData(7, 3, "rgb8")]
    [InlineData(7, 3, "rgba8")]
    [InlineData(7, 3, "bgra8")]
    [InlineData(33, 65, "rgb8")]
    [InlineData(33, 65, "rgba8")]
    [InlineData(33, 65, "bgra8")]
    [InlineData(300, 300, "rgba8")]
    public void Encodes_decode_back(int width, int height, string name)
    {
        PixelFormat format = FormatOf(name);
        byte[] pixels = Noise(width, height, format.ChannelCount);

        byte[] file = Encode([Frame(pixels, width, height, format)]);

        Assert.Equal(QoiFiles.End, file[^QoiFiles.End.Length..]);
        DecodesBack(file, pixels, format, width, height);
    }

    // The noise takes every kind of chunk, so a round trip of it covers them all.
    [Fact]
    public void The_noise_holds_every_kind_of_chunk()
    {
        byte[] file = Encode([Frame(Noise(33, 65, 4), 33, 65, PixelFormat.Rgba8)]);
        var kinds = new HashSet<string>();
        int at = QoiFiles.HeaderBytes;
        while (at < file.Length - QoiFiles.End.Length)
        {
            byte tag = file[at];
            (string kind, int length) = tag switch
            {
                0xFE => ("rgb", 4),
                0xFF => ("rgba", 5),
                _ => (tag >> 6) switch
                {
                    0 => ("index", 1),
                    1 => ("diff", 1),
                    2 => ("luma", 2),
                    _ => ("run", 1),
                },
            };
            kinds.Add(kind);
            at += length;
        }

        Assert.Equal(file.Length - QoiFiles.End.Length, at);
        Assert.Equal(["diff", "index", "luma", "rgb", "rgba", "run"], kinds.Order());
    }

    [Fact]
    public void A_wider_stride_gives_the_same_bytes()
    {
        byte[] pixels = Noise(33, 65, 3);
        const int Stride = (33 * 3) + 5;
        var padded = new byte[Stride * 65];
        Array.Fill(padded, (byte)0xA5);
        for (int y = 0; y < 65; y++)
            pixels.AsSpan(y * 99, 99).CopyTo(padded.AsSpan(y * Stride));
        using PixelBuffer wide = PixelBuffer.Wrap(padded, 33, 65, PixelFormat.Rgb8, Stride);

        byte[] file = Encode([new EncodeFrame(wide)]);

        Assert.Equal(Encode([Frame(pixels, 33, 65, PixelFormat.Rgb8)]), file);
    }

    [Fact]
    public void The_frame_is_read_before_the_next_one_is_asked_for()
    {
        byte[] pixels = Noise(33, 65, 4);
        static IEnumerable<EncodeFrame> Once(byte[] source)
        {
            byte[] copy = [.. source];
            using (PixelBuffer buffer = PixelBuffer.Wrap(copy, 33, 65, PixelFormat.Rgba8, 33 * 4))
                yield return new EncodeFrame(buffer);
            Array.Clear(copy);
        }

        byte[] file = Encode(Once(pixels));

        DecodesBack(file, pixels, PixelFormat.Rgba8, 33, 65);
    }

    [Fact]
    public void The_codec_says_what_it_encodes()
    {
        Assert.Equal(CodecCapabilities.Decode | CodecCapabilities.Encode, Codec.Capabilities);
        Assert.Equal([PixelFormat.Rgb8, PixelFormat.Rgba8, PixelFormat.Bgra8], Codec.EncodeFormats);
        Assert.False(new QoiEncoderOptions().LinearColorspace);
        Assert.Throws<ArgumentNullException>(() => Codec.Encode(null!, Stream.Null, new EncoderOptions(), default));
        Assert.Throws<ArgumentNullException>(() => Codec.Encode([], null!, new EncoderOptions(), default));
        Assert.Throws<ArgumentNullException>(() => Codec.Encode([], Stream.Null, null!, default));
    }

    [Theory]
    [InlineData("gray8")]
    [InlineData("rgba16")]
    [InlineData("rgba8-premultiplied")]
    [InlineData("empty")]
    [InlineData("two-frames")]
    public void Refused_encodes_write_nothing(string name)
    {
        EncodeFrame[] frames = name switch
        {
            "gray8" => [Frame(new byte[16], 4, 4, PixelFormat.Gray8)],
            "rgba16" => [Frame(new byte[128], 4, 4, PixelFormat.Rgba16)],
            "rgba8-premultiplied" => [Frame(new byte[64], 4, 4, Premultiplied)],
            "empty" => [],
            "two-frames" => [Frame(Noise(4, 4, 3), 4, 4, PixelFormat.Rgb8), Frame(Noise(4, 4, 3), 4, 4, PixelFormat.Rgb8)],
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() => Codec.Encode(frames, output, new QoiEncoderOptions(), default));

        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Encoding_checks_cancellation_per_band()
    {
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        using var output = new MemoryStream();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != CodecCheckpoints.QoiEncodeBand)
                return;
            seen.Add(position);
            cts.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.Encode([Frame(Noise(1, 600, 4), 1, 600, PixelFormat.Rgba8)], output, new QoiEncoderOptions(), cts.Token)
            );
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L], seen);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void An_image_of_600_rows_has_a_check_for_each_band()
    {
        var seen = new List<long>();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint == CodecCheckpoints.QoiEncodeBand)
                seen.Add(position);
        };
        try
        {
            Encode([Frame(Noise(1, 600, 3), 1, 600, PixelFormat.Rgb8)]);
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L, 256L, 512L], seen);
    }

    // An image of one band has one check, and a token cancelled after it still stops the encode before a byte.
    [Fact]
    public void A_cancel_at_the_only_band_writes_nothing()
    {
        using var cts = new CancellationTokenSource();
        using var output = new MemoryStream();
        CodecCheckpoints.Hook = (checkpoint, _) =>
        {
            if (checkpoint == CodecCheckpoints.QoiEncodeBand)
                cts.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.Encode([Frame(Noise(4, 4, 3), 4, 4, PixelFormat.Rgb8)], output, new QoiEncoderOptions(), cts.Token)
            );
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal(0, output.Length);
    }
}
