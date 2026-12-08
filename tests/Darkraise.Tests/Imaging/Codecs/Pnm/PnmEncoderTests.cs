using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using ChannelOrder = Darkraise.Imaging.Pixels.ChannelOrder;
using ColorModel = Darkraise.Imaging.Pixels.ColorModel;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using SampleType = Darkraise.Imaging.Pixels.SampleType;

namespace Darkraise.Imaging.Tests.Codecs.Pnm;

// PNM, PAM and PFM encoding. A frame's 16-bit and float samples are in host byte order; a file stores a 16-bit sample
// most significant byte first and a float least significant byte first. A bitmap's bit is 1 for the sample 0.
public sealed class PnmEncoderTests
{
    private const int Width = 33;
    private const int Height = 65;

    private static readonly PnmCodec Codec = new();

    private static readonly PixelFormat GrayFloat = new(ColorModel.Gray, SampleType.Float32);
    private static readonly PixelFormat RgbFloat = new(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb);

    // A frame's pixels by the name of its format. Every sample differs from the one before it and each type's range
    // is covered from end to end; "bits" is a Gray8 frame of the samples 0 and 255 alone.
    private static (byte[] Pixels, PixelFormat Format) Input(string name, int width, int height)
    {
        PixelFormat format = name switch
        {
            "bits" or "gray8" => PixelFormat.Gray8,
            "gray16" => PixelFormat.Gray16,
            "gray-alpha8" => PixelFormat.GrayAlpha8,
            "gray-alpha16" => PixelFormat.GrayAlpha16,
            "rgb8" => PixelFormat.Rgb8,
            "rgb16" => PixelFormat.Rgb16,
            "rgba8" => PixelFormat.Rgba8,
            "rgba16" => PixelFormat.Rgba16,
            "bgra8" => PixelFormat.Bgra8,
            "gray-float" => GrayFloat,
            "rgb-float" => RgbFloat,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        var pixels = new byte[format.MinStride(0, width) * height];
        if (name == "bits")
        {
            for (int k = 0; k < pixels.Length; k++)
                pixels[k] = k % 3 == 0 || k % 7 == 2 ? (byte)0 : (byte)255;
        }
        else if (format.SampleType == SampleType.UInt8)
        {
            for (int k = 0; k < pixels.Length; k++)
                pixels[k] = (byte)((k * 37) + 11);
        }
        else if (format.SampleType == SampleType.UInt16)
        {
            Span<ushort> wide = MemoryMarshal.Cast<byte, ushort>(pixels.AsSpan());
            for (int k = 0; k < wide.Length; k++)
                wide[k] = (ushort)((k * 4099) + 257);
            wide[0] = 0;
            wide[^1] = ushort.MaxValue;
        }
        else
        {
            Span<float> floats = MemoryMarshal.Cast<byte, float>(pixels.AsSpan());
            for (int k = 0; k < floats.Length; k++)
                floats[k] = (k * 0.37f) - 3.5f;
            floats[0] = -0f;
            floats[^1] = float.MaxValue;
        }
        return (pixels, format);
    }

    private static byte[] Words(params ushort[] samples) => MemoryMarshal.AsBytes<ushort>(samples).ToArray();

    private static byte[] Floats(params float[] samples) => MemoryMarshal.AsBytes<float>(samples).ToArray();

    private static EncodeFrame Frame(byte[] pixels, int width, int height, PixelFormat format) =>
        new(PixelBuffer.Wrap(pixels, width, height, format, format.MinStride(0, width)));

    private static EncodeFrame Frame(string input, int width, int height)
    {
        (byte[] pixels, PixelFormat format) = Input(input, width, height);
        return Frame(pixels, width, height, format);
    }

    private static byte[] Encode(IEnumerable<EncodeFrame> frames, EncoderOptions options, CancellationToken ct = default)
    {
        using var output = new MemoryStream();
        Codec.Encode(frames, output, options, ct);
        return output.ToArray();
    }

    // The file decodes without a warning to the frame's pixels in the frame's format; a Bgra8 frame comes back as
    // Rgba8, the same colours with red and blue in the other order.
    private static void DecodesBack(byte[] file, byte[] pixels, PixelFormat format, int width, int height)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);
        byte[] expected = pixels;
        if (format == PixelFormat.Bgra8)
        {
            format = PixelFormat.Rgba8;
            expected = [.. pixels];
            for (int k = 0; k < expected.Length; k += 4)
                (expected[k], expected[k + 2]) = (expected[k + 2], expected[k]);
        }

        Assert.Empty(info.Warnings);
        Assert.Equal((width, height), (info.Width, info.Height));
        Assert.Equal(format, info.PixelFormat);
        Assert.Equal(expected, sink.Pixels);
    }

    private static string Latin1(byte[] file, int count) => Encoding.Latin1.GetString(file, 0, count);

    private static string PamHeader(int width, int height, int depth, int maxval, string tupleType) =>
        $"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH {depth}\nMAXVAL {maxval}\nTUPLTYPE {tupleType}\nENDHDR\n";

    private sealed record Case(PnmFormat Format, bool Plain, string Input, string Magic)
    {
        internal PnmEncoderOptions Options => new() { Format = Format, Plain = Plain };
    }

    private static readonly string[] Names =
    [
        "pbm",
        "pbm-plain",
        "pgm-8",
        "pgm-8-plain",
        "pgm-16",
        "pgm-16-plain",
        "ppm-8",
        "ppm-8-plain",
        "ppm-16",
        "ppm-16-plain",
        "pam-gray8",
        "pam-gray16",
        "pam-gray-alpha8",
        "pam-gray-alpha16",
        "pam-rgb8",
        "pam-rgb16",
        "pam-rgba8",
        "pam-rgba16",
        "pam-bgra8",
        "pfm-gray",
        "pfm-rgb",
    ];

    private static Case CaseOf(string name) =>
        name switch
        {
            "pbm" => new(PnmFormat.Pbm, false, "bits", "P4"),
            "pbm-plain" => new(PnmFormat.Pbm, true, "bits", "P1"),
            "pgm-8" => new(PnmFormat.Pgm, false, "gray8", "P5"),
            "pgm-8-plain" => new(PnmFormat.Pgm, true, "gray8", "P2"),
            "pgm-16" => new(PnmFormat.Pgm, false, "gray16", "P5"),
            "pgm-16-plain" => new(PnmFormat.Pgm, true, "gray16", "P2"),
            "ppm-8" => new(PnmFormat.Ppm, false, "rgb8", "P6"),
            "ppm-8-plain" => new(PnmFormat.Ppm, true, "rgb8", "P3"),
            "ppm-16" => new(PnmFormat.Ppm, false, "rgb16", "P6"),
            "ppm-16-plain" => new(PnmFormat.Ppm, true, "rgb16", "P3"),
            "pfm-gray" => new(PnmFormat.Pfm, false, "gray-float", "Pf"),
            "pfm-rgb" => new(PnmFormat.Pfm, false, "rgb-float", "PF"),
            _ when name.StartsWith("pam-", StringComparison.Ordinal) => new(PnmFormat.Pam, false, name[4..], "P7"),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    public static IEnumerable<TheoryDataRow<string>> Formats() => Names.Select(name => new TheoryDataRow<string>(name));

    [Theory]
    [InlineData("gray8", "P5\n33 65\n255\n")]
    [InlineData("gray16", "P5\n33 65\n65535\n")]
    [InlineData("rgb8", "P6\n33 65\n255\n")]
    [InlineData("rgb16", "P6\n33 65\n65535\n")]
    [InlineData("gray-alpha8", "P7\nWIDTH 33\nHEIGHT 65\nDEPTH 2\nMAXVAL 255\nTUPLTYPE GRAYSCALE_ALPHA\nENDHDR\n")]
    [InlineData("gray-alpha16", "P7\nWIDTH 33\nHEIGHT 65\nDEPTH 2\nMAXVAL 65535\nTUPLTYPE GRAYSCALE_ALPHA\nENDHDR\n")]
    [InlineData("rgba8", "P7\nWIDTH 33\nHEIGHT 65\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n")]
    [InlineData("rgba16", "P7\nWIDTH 33\nHEIGHT 65\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n")]
    [InlineData("bgra8", "P7\nWIDTH 33\nHEIGHT 65\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n")]
    [InlineData("rgb-float", "PF\n33 65\n-1.0\n")]
    [InlineData("gray-float", "Pf\n33 65\n-1.0\n")]
    public void Auto_picks_the_format_by_input(string input, string header)
    {
        (byte[] pixels, PixelFormat format) = Input(input, Width, Height);

        byte[] file = Encode([Frame(pixels, Width, Height, format)], new PnmEncoderOptions());

        Assert.Equal(header, Latin1(file, header.Length));
        Assert.Equal(header.Length + pixels.Length, file.Length);
        DecodesBack(file, pixels, format, Width, Height);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Each_format_decodes_back(string name)
    {
        Case c = CaseOf(name);
        (byte[] pixels, PixelFormat format) = Input(c.Input, Width, Height);

        byte[] file = Encode([Frame(pixels, Width, Height, format)], c.Options);

        Assert.Equal(c.Magic + "\n", Latin1(file, 3));
        DecodesBack(file, pixels, format, Width, Height);
    }

    [Theory]
    [InlineData("pgm-plain")]
    [InlineData("pgm-plain-wrapped")]
    [InlineData("pbm-plain")]
    [InlineData("pbm-plain-wrapped")]
    [InlineData("pbm")]
    [InlineData("pgm-16")]
    [InlineData("ppm-8")]
    [InlineData("ppm-16-plain")]
    [InlineData("pam-gray8")]
    [InlineData("pam-gray-alpha16")]
    [InlineData("pam-rgb16")]
    [InlineData("pam-bgra8")]
    public void Small_images_are_these_bytes(string name)
    {
        string seventeen = string.Join(' ', Enumerable.Repeat("255", 17));
        (EncodeFrame Frame, PnmFormat Format, bool Plain, byte[] Expected) small = name switch
        {
            "pgm-plain" => (
                Frame([0, 7, 255, 100, 5, 9], 3, 2, PixelFormat.Gray8),
                PnmFormat.Pgm,
                true,
                PnmFiles.Text("P2\n3 2\n255\n0 7 255\n100 5 9\n")
            ),
            // Seventeen samples of three digits fill 67 characters; one of two digits more makes exactly 70, and the
            // next token starts a line.
            "pgm-plain-wrapped" => (
                Frame([.. Enumerable.Repeat((byte)255, 17), 99, 7], 19, 1, PixelFormat.Gray8),
                PnmFormat.Pgm,
                true,
                PnmFiles.Text($"P2\n19 1\n255\n{seventeen} 99\n7\n")
            ),
            "pbm-plain" => (
                Frame([0, 255, 0, 255, 255, 0], 3, 2, PixelFormat.Gray8),
                PnmFormat.Pbm,
                true,
                PnmFiles.Text("P1\n3 2\n101\n001\n")
            ),
            "pbm-plain-wrapped" => (
                Frame([.. Enumerable.Repeat((byte)255, 70), 0], 71, 1, PixelFormat.Gray8),
                PnmFormat.Pbm,
                true,
                PnmFiles.Text($"P1\n71 1\n{new string('0', 70)}\n1\n")
            ),
            // The bits 1001 1110 and 10, then a row of white: each row ends on a whole byte.
            "pbm" => (
                Frame([0, 255, 255, 0, 0, 0, 0, 255, 0, 255, .. Enumerable.Repeat((byte)255, 10)], 10, 2, PixelFormat.Gray8),
                PnmFormat.Pbm,
                false,
                PnmFiles.File("P4\n10 2\n", 0x9E, 0x80, 0x00, 0x00)
            ),
            "pgm-16" => (
                Frame(Words(0x0102, 0xFFFE), 2, 1, PixelFormat.Gray16),
                PnmFormat.Pgm,
                false,
                PnmFiles.File("P5\n2 1\n65535\n", 0x01, 0x02, 0xFF, 0xFE)
            ),
            "ppm-8" => (
                Frame([1, 2, 3, 4, 5, 6], 2, 1, PixelFormat.Rgb8),
                PnmFormat.Ppm,
                false,
                PnmFiles.File("P6\n2 1\n255\n", 1, 2, 3, 4, 5, 6)
            ),
            "ppm-16-plain" => (
                Frame(Words(1, 256, 65535), 1, 1, PixelFormat.Rgb16),
                PnmFormat.Ppm,
                true,
                PnmFiles.Text("P3\n1 1\n65535\n1 256 65535\n")
            ),
            "pam-gray8" => (
                Frame([9, 200], 2, 1, PixelFormat.Gray8),
                PnmFormat.Pam,
                false,
                PnmFiles.Pam(2, 1, 1, 255, "GRAYSCALE", 9, 200)
            ),
            "pam-gray-alpha16" => (
                Frame(Words(0x1234, 0xABCD), 1, 1, PixelFormat.GrayAlpha16),
                PnmFormat.Pam,
                false,
                PnmFiles.Pam(1, 1, 2, 65535, "GRAYSCALE_ALPHA", 0x12, 0x34, 0xAB, 0xCD)
            ),
            "pam-rgb16" => (
                Frame(Words(0x0A0B, 0x0C0D, 0x0E0F), 1, 1, PixelFormat.Rgb16),
                PnmFormat.Pam,
                false,
                PnmFiles.Pam(1, 1, 3, 65535, "RGB", 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F)
            ),
            // Blue 1, green 2, red 3, alpha 4 is stored red first.
            "pam-bgra8" => (
                Frame([1, 2, 3, 4], 1, 1, PixelFormat.Bgra8),
                PnmFormat.Pam,
                false,
                PnmFiles.Pam(1, 1, 4, 255, "RGB_ALPHA", 3, 2, 1, 4)
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        byte[] file = Encode([small.Frame], new PnmEncoderOptions { Format = small.Format, Plain = small.Plain });

        Assert.Equal(small.Expected, file);
    }

    [Theory]
    [InlineData("pbm-plain", 150, 3)]
    [InlineData("pgm-8-plain", 33, 65)]
    [InlineData("pgm-16-plain", 33, 65)]
    [InlineData("ppm-8-plain", 33, 65)]
    [InlineData("ppm-16-plain", 33, 65)]
    public void Plain_lines_hold_at_most_70_characters(string name, int width, int height)
    {
        Case c = CaseOf(name);
        (byte[] pixels, PixelFormat format) = Input(c.Input, width, height);

        byte[] file = Encode([Frame(pixels, width, height, format)], c.Options);

        string[] lines = Latin1(file, file.Length).Split('\n');
        Assert.All(lines, line => Assert.True(line.Length <= 70, line));
        // The lines are filled, not one sample each: a token is at most five characters and a space.
        Assert.Contains(lines, line => line.Length > 64);
        // Every image row starts a line: three header lines, then at least one line a row.
        Assert.True(lines.Length > 3 + height);
        DecodesBack(file, pixels, format, width, height);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pfm_is_little_endian_and_bottom_up(bool colour)
    {
        float[] top = colour ? [1f, 2f, 3f, 4f, 5f, 6f] : [1f, 2f];
        float[] bottom = colour ? [-0.5f, 0.25f, 1e30f, 7f, 8f, 9f] : [-0.5f, 1e30f];
        EncodeFrame frame = Frame(Floats([.. top, .. bottom]), 2, 2, colour ? RgbFloat : GrayFloat);

        byte[] file = Encode([frame], new PnmEncoderOptions { Format = PnmFormat.Pfm });

        Assert.Equal(PnmFiles.Pfm(colour, 2, 2, "-1.0", bigEndian: false, [.. bottom, .. top]), file);
    }

    [Theory]
    [InlineData("pgm-of-rgba8")]
    [InlineData("pgm-of-gray-alpha8")]
    [InlineData("pgm-of-rgb8")]
    [InlineData("pgm-of-float")]
    [InlineData("ppm-of-rgba8")]
    [InlineData("ppm-of-bgra8")]
    [InlineData("ppm-of-gray8")]
    [InlineData("ppm-of-float")]
    [InlineData("pam-of-float")]
    [InlineData("pfm-of-rgb8")]
    [InlineData("pfm-of-gray16")]
    [InlineData("pbm-of-sample-7")]
    [InlineData("pbm-plain-of-sample-7")]
    [InlineData("pbm-of-gray16")]
    [InlineData("pbm-of-rgb8")]
    [InlineData("pbm-of-float")]
    [InlineData("plain-pam")]
    [InlineData("plain-pfm")]
    [InlineData("plain-auto-of-rgba8")]
    [InlineData("plain-auto-of-float")]
    [InlineData("bgra16-frame")]
    [InlineData("empty")]
    [InlineData("two-frames")]
    public void Refused_encodes_write_nothing(string name)
    {
        static EncodeFrame Of(string input) => Frame(input, 4, 4);
        // The sample that is neither black nor white is the last one, so the whole frame is read to find it.
        byte[] seven = Input("bits", 4, 4).Pixels;
        seven[^1] = 7;
        (EncodeFrame[] Frames, PnmFormat Format, bool Plain) refused = name switch
        {
            "pgm-of-rgba8" => ([Of("rgba8")], PnmFormat.Pgm, false),
            "pgm-of-gray-alpha8" => ([Of("gray-alpha8")], PnmFormat.Pgm, false),
            "pgm-of-rgb8" => ([Of("rgb8")], PnmFormat.Pgm, false),
            "pgm-of-float" => ([Of("gray-float")], PnmFormat.Pgm, false),
            "ppm-of-rgba8" => ([Of("rgba8")], PnmFormat.Ppm, false),
            "ppm-of-bgra8" => ([Of("bgra8")], PnmFormat.Ppm, false),
            "ppm-of-gray8" => ([Of("gray8")], PnmFormat.Ppm, false),
            "ppm-of-float" => ([Of("rgb-float")], PnmFormat.Ppm, false),
            "pam-of-float" => ([Of("rgb-float")], PnmFormat.Pam, false),
            "pfm-of-rgb8" => ([Of("rgb8")], PnmFormat.Pfm, false),
            "pfm-of-gray16" => ([Of("gray16")], PnmFormat.Pfm, false),
            "pbm-of-sample-7" => ([Frame(seven, 4, 4, PixelFormat.Gray8)], PnmFormat.Pbm, false),
            "pbm-plain-of-sample-7" => ([Frame(seven, 4, 4, PixelFormat.Gray8)], PnmFormat.Pbm, true),
            "pbm-of-gray16" => ([Frame(new byte[32], 4, 4, PixelFormat.Gray16)], PnmFormat.Pbm, false),
            "pbm-of-rgb8" => ([Frame(new byte[48], 4, 4, PixelFormat.Rgb8)], PnmFormat.Pbm, false),
            "pbm-of-float" => ([Frame(new byte[64], 4, 4, GrayFloat)], PnmFormat.Pbm, false),
            "plain-pam" => ([Of("rgba8")], PnmFormat.Pam, true),
            "plain-pfm" => ([Of("rgb-float")], PnmFormat.Pfm, true),
            "plain-auto-of-rgba8" => ([Of("rgba8")], PnmFormat.Auto, true),
            "plain-auto-of-float" => ([Of("gray-float")], PnmFormat.Auto, true),
            "bgra16-frame" => ([Frame(new byte[128], 4, 4, PixelFormat.Bgra16)], PnmFormat.Auto, false),
            "empty" => ([], PnmFormat.Auto, false),
            "two-frames" => ([Of("gray8"), Of("gray8")], PnmFormat.Auto, false),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        using var output = new MemoryStream();
        var options = new PnmEncoderOptions { Format = refused.Format, Plain = refused.Plain };

        Assert.Throws<ArgumentException>(() => Codec.Encode(refused.Frames, output, options, default));

        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(-1)]
    [InlineData(6)]
    public void Options_refuse_an_undefined_format(int value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PnmEncoderOptions { Format = (PnmFormat)value });

    [Fact]
    public void The_codec_encodes_with_Auto_and_the_raw_form_by_default()
    {
        var defaults = new PnmEncoderOptions();
        byte[] file = Encode([Frame("rgb8", 4, 4)], new EncoderOptions());

        Assert.Equal(PnmFormat.Auto, defaults.Format);
        Assert.False(defaults.Plain);
        Assert.Equal(
            [PnmFormat.Auto, PnmFormat.Pbm, PnmFormat.Pgm, PnmFormat.Ppm, PnmFormat.Pam, PnmFormat.Pfm],
            Enum.GetValues<PnmFormat>()
        );
        Assert.Equal(0, (int)PnmFormat.Auto);
        Assert.Equal("P6\n4 4\n255\n", Latin1(file, 11));
        Assert.Equal(Encode([Frame("rgb8", 4, 4)], defaults), file);
    }

    // Plain with Auto is the plain form of what Auto picks, where there is one.
    [Theory]
    [InlineData("gray16", "P2\n")]
    [InlineData("rgb8", "P3\n")]
    public void Auto_with_Plain_writes_the_plain_form(string input, string magic)
    {
        (byte[] pixels, PixelFormat format) = Input(input, Width, Height);

        byte[] file = Encode([Frame(pixels, Width, Height, format)], new PnmEncoderOptions { Plain = true });

        Assert.Equal(magic, Latin1(file, 3));
        DecodesBack(file, pixels, format, Width, Height);
    }

    [Fact]
    public void The_codec_says_what_it_encodes()
    {
        Assert.Equal(CodecCapabilities.Decode | CodecCapabilities.Encode, Codec.Capabilities);
        Assert.Equal(
            [
                PixelFormat.Gray8,
                PixelFormat.Gray16,
                PixelFormat.GrayAlpha8,
                PixelFormat.GrayAlpha16,
                PixelFormat.Rgb8,
                PixelFormat.Rgb16,
                PixelFormat.Rgba8,
                PixelFormat.Rgba16,
                PixelFormat.Bgra8,
                GrayFloat,
                RgbFloat,
            ],
            Codec.EncodeFormats
        );
        Assert.Throws<ArgumentNullException>(() => Codec.Encode(null!, Stream.Null, new EncoderOptions(), default));
        Assert.Throws<ArgumentNullException>(() => Codec.Encode([], null!, new EncoderOptions(), default));
        Assert.Throws<ArgumentNullException>(() => Codec.Encode([], Stream.Null, null!, default));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_wider_stride_gives_the_same_bytes(string name)
    {
        Case c = CaseOf(name);
        (byte[] pixels, PixelFormat format) = Input(c.Input, Width, Height);
        int rowBytes = format.MinStride(0, Width);
        int stride = rowBytes + 8;
        var padded = new byte[stride * Height];
        Array.Fill(padded, (byte)0xA5);
        for (int y = 0; y < Height; y++)
            pixels.AsSpan(y * rowBytes, rowBytes).CopyTo(padded.AsSpan(y * stride));
        using PixelBuffer wide = PixelBuffer.Wrap(padded, Width, Height, format, stride);

        byte[] file = Encode([new EncodeFrame(wide)], c.Options);

        Assert.Equal(Encode([Frame(pixels, Width, Height, format)], c.Options), file);
    }

    [Fact]
    public void The_frame_is_read_before_the_next_one_is_asked_for()
    {
        (byte[] pixels, PixelFormat format) = Input("rgb16", Width, Height);
        static IEnumerable<EncodeFrame> Once(byte[] source, PixelFormat format)
        {
            byte[] copy = [.. source];
            using (PixelBuffer buffer = PixelBuffer.Wrap(copy, Width, Height, format, format.MinStride(0, Width)))
                yield return new EncodeFrame(buffer);
            Array.Clear(copy);
        }

        byte[] file = Encode(Once(pixels, format), new PnmEncoderOptions());

        DecodesBack(file, pixels, format, Width, Height);
    }

    [Theory]
    [InlineData("pbm")]
    [InlineData("pbm-plain")]
    [InlineData("pgm-8")]
    [InlineData("pgm-16-plain")]
    [InlineData("ppm-16")]
    [InlineData("pam-bgra8")]
    [InlineData("pfm-gray")]
    public void Encoding_checks_cancellation_per_band(string name)
    {
        Case c = CaseOf(name);
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        using var output = new MemoryStream();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != CodecCheckpoints.PnmEncodeBand)
                return;
            seen.Add(position);
            cts.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.Encode([Frame(c.Input, 1, 600)], output, c.Options, cts.Token)
            );
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L], seen);
        Assert.Equal(0, output.Length);
    }

    // An image of one band has one check, and a token cancelled after it still stops the encode before a byte.
    [Fact]
    public void A_cancel_at_the_only_band_writes_nothing()
    {
        using var cts = new CancellationTokenSource();
        using var output = new MemoryStream();
        CodecCheckpoints.Hook = (checkpoint, _) =>
        {
            if (checkpoint == CodecCheckpoints.PnmEncodeBand)
                cts.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.Encode([Frame("rgb8", 4, 4)], output, new PnmEncoderOptions(), cts.Token)
            );
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal(0, output.Length);
    }

    // A PFM's first stored row is the image's last, and the position counts the rows stored.
    [Theory]
    [InlineData("pgm-8")]
    [InlineData("ppm-8-plain")]
    [InlineData("pfm-rgb")]
    public void An_uncancelled_encode_checks_every_band(string name)
    {
        Case c = CaseOf(name);
        var seen = new List<long>();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint == CodecCheckpoints.PnmEncodeBand)
                seen.Add(position);
        };
        try
        {
            Encode([Frame(c.Input, 1, 600)], c.Options);
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L, 256L, 512L], seen);
    }
}
