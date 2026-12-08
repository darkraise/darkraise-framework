using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Bmp;

public sealed class BmpEncoderTests
{
    private const int Width = 33;
    private const int Height = 65;
    private const int FileHeader = 14;
    private const uint Embedded = 0x4D424544; // 'MBED'
    private const uint Srgb = 0x73524742; // 'sRGB'

    private static readonly BmpCodec Codec = new();

    // Multiplying by an odd number permutes 24 bits, so every k gives another colour.
    private static uint Colour(int k) => 0xFF000000u | ((uint)(k * 0x3B5F17) & 0xFFFFFF);

    private static uint Many(int x, int y) =>
        0xFF000000u
        | ((uint)((x * 7) + (y * 3)) & 0xFF) << 16
        | ((uint)((x * 5) ^ (y * 11)) & 0xFF) << 8
        | ((uint)(x + (y * 13)) & 0xFF);

    private static uint WithAlpha(int x, int y) => (Many(x, y) & 0xFFFFFF) | ((uint)((x * 8) + y) & 0xFF) << 24;

    // Straight Bgra8 rows from 0xAARRGGBB values; y = 0 is the top row.
    private static byte[] Image(int width, int height, Func<int, int, uint> argb)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            BinaryPrimitives.WriteUInt32LittleEndian(pixels.AsSpan(((y * width) + x) * 4), argb(x, y));
        return pixels;
    }

    private static byte[] Opaque(byte[] bgra)
    {
        byte[] copy = [.. bgra];
        for (int i = 3; i < copy.Length; i += 4)
            copy[i] = 255;
        return copy;
    }

    private static byte[] SwapRedAndBlue(byte[] pixels)
    {
        byte[] copy = [.. pixels];
        for (int i = 0; i < copy.Length; i += 4)
            (copy[i], copy[i + 2]) = (copy[i + 2], copy[i]);
        return copy;
    }

    private static byte[] Profile(int size)
    {
        var profile = new byte[size];
        for (int i = 0; i < size; i++)
            profile[i] = (byte)((i * 7) + 3);
        return profile;
    }

    private static EncodeFrame Frame(byte[] pixels, int width, int height, PixelFormat? format = null) =>
        new(PixelBuffer.Wrap(pixels, width, height, format ?? PixelFormat.Bgra8, width * 4));

    private static byte[] Encode(IEnumerable<EncodeFrame> frames, EncoderOptions options, CancellationToken ct = default)
    {
        using var output = new MemoryStream();
        Codec.Encode(frames, output, options, ct);
        return output.ToArray();
    }

    private static byte[] Encode(byte[] bgra, int width, int height, BmpEncoderOptions options) =>
        Encode([Frame(bgra, width, height)], options);

    // The decoded Bgra8 pixels of a file that decodes without a warning at the given size.
    private static byte[] Decoded(byte[] file, int width, int height)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);
        Assert.Empty(info.Warnings);
        Assert.Equal((width, height), (info.Width, info.Height));
        Assert.Equal(PixelFormat.Bgra8, info.PixelFormat);
        return sink.Pixels;
    }

    private static uint U32(byte[] file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset));

    private static int U16(byte[] file, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset));

    // The image the shared reducer gives for these pixels, as opaque Bgra8.
    internal static byte[] Reduced(
        byte[] bgra,
        int width,
        int height,
        int colours,
        PaletteQuantizer quantizer,
        PaletteDither dither
    )
    {
        var rgb = new uint[width * height];
        for (int i = 0; i < rgb.Length; i++)
            rgb[i] = BinaryPrimitives.ReadUInt32LittleEndian(bgra.AsSpan(i * 4)) & 0xFFFFFF;
        PaletteResult result = PaletteReducer.Reduce(rgb, width, height, colours, quantizer, dither, default);
        var pixels = new byte[bgra.Length];
        for (int i = 0; i < rgb.Length; i++)
        {
            int entry = result.Indices[i] * 3;
            pixels[i * 4] = result.Palette[entry + 2];
            pixels[(i * 4) + 1] = result.Palette[entry + 1];
            pixels[(i * 4) + 2] = result.Palette[entry];
            pixels[(i * 4) + 3] = 255;
        }
        return pixels;
    }

    // What a channel stored in fewer bits decodes to: its top bits, widened by bit replication.
    private static byte[] Narrowed(byte[] bgra, int greenBits)
    {
        static byte Keep(byte value, int bits) => (byte)(((value >> (8 - bits)) << (8 - bits)) | (value >> bits));
        var pixels = new byte[bgra.Length];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            pixels[i] = Keep(bgra[i], 5);
            pixels[i + 1] = Keep(bgra[i + 1], greenBits);
            pixels[i + 2] = Keep(bgra[i + 2], 5);
            pixels[i + 3] = 255;
        }
        return pixels;
    }

    [Theory]
    [InlineData("rgb24-opaque")]
    [InlineData("rgb24-drops-alpha")]
    [InlineData("argb32-alpha")]
    [InlineData("argb32-transparent")]
    [InlineData("indexed8-16")]
    [InlineData("indexed4-16")]
    [InlineData("indexed1-2")]
    [InlineData("indexed8-rle-16")]
    [InlineData("indexed4-rle-16")]
    [InlineData("indexed8-257")]
    [InlineData("indexed8-257-wu-diffused")]
    [InlineData("indexed4-257-ordered")]
    [InlineData("indexed1-16")]
    [InlineData("rgb555")]
    [InlineData("rgb565")]
    public void Each_depth_decodes_back(string name)
    {
        byte[] many = Image(Width, Height, Many);
        byte[] alpha = Image(Width, Height, WithAlpha);
        byte[] sixteen = Image(Width, Height, (x, y) => Colour((x + (y * 3)) % 16));
        byte[] two = Image(Width, Height, (x, y) => Colour(((x / 3) + y) % 2));
        byte[] tooMany = Image(Width, Height, (x, y) => Colour((x + (y * Width)) % 257));
        const PaletteQuantizer Wu = PaletteQuantizer.Wu;
        const PaletteDither Diffused = PaletteDither.FloydSteinberg;
        (byte[] input, BmpEncoderOptions options, byte[] expected) = name switch
        {
            "rgb24-opaque" => (many, new BmpEncoderOptions { Depth = BmpDepth.Rgb24 }, many),
            "rgb24-drops-alpha" => (alpha, new BmpEncoderOptions { Depth = BmpDepth.Rgb24 }, Opaque(alpha)),
            "argb32-alpha" => (alpha, new BmpEncoderOptions { Depth = BmpDepth.Argb32 }, alpha),
            "argb32-transparent" => (
                Image(Width, Height, (x, y) => Many(x, y) & 0xFFFFFF),
                new BmpEncoderOptions { Depth = BmpDepth.Argb32 },
                Image(Width, Height, (x, y) => Many(x, y) & 0xFFFFFF)
            ),
            "indexed8-16" => (sixteen, new BmpEncoderOptions { Depth = BmpDepth.Indexed8 }, sixteen),
            "indexed4-16" => (sixteen, new BmpEncoderOptions { Depth = BmpDepth.Indexed4 }, sixteen),
            "indexed1-2" => (two, new BmpEncoderOptions { Depth = BmpDepth.Indexed1 }, two),
            "indexed8-rle-16" => (sixteen, new BmpEncoderOptions { Depth = BmpDepth.Indexed8, Rle = true }, sixteen),
            "indexed4-rle-16" => (sixteen, new BmpEncoderOptions { Depth = BmpDepth.Indexed4, Rle = true }, sixteen),
            "indexed8-257" => (
                tooMany,
                new BmpEncoderOptions { Depth = BmpDepth.Indexed8 },
                Reduced(tooMany, Width, Height, 256, PaletteQuantizer.MedianCut, PaletteDither.None)
            ),
            "indexed8-257-wu-diffused" => (
                many,
                new BmpEncoderOptions
                {
                    Depth = BmpDepth.Indexed8,
                    Quantizer = Wu,
                    Dither = Diffused,
                },
                Reduced(many, Width, Height, 256, Wu, Diffused)
            ),
            "indexed4-257-ordered" => (
                many,
                new BmpEncoderOptions { Depth = BmpDepth.Indexed4, Dither = PaletteDither.Ordered },
                Reduced(many, Width, Height, 16, PaletteQuantizer.MedianCut, PaletteDither.Ordered)
            ),
            "indexed1-16" => (
                sixteen,
                new BmpEncoderOptions { Depth = BmpDepth.Indexed1 },
                Reduced(sixteen, Width, Height, 2, PaletteQuantizer.MedianCut, PaletteDither.None)
            ),
            "rgb555" => (alpha, new BmpEncoderOptions { Depth = BmpDepth.Rgb555 }, Narrowed(alpha, 5)),
            "rgb565" => (alpha, new BmpEncoderOptions { Depth = BmpDepth.Rgb565 }, Narrowed(alpha, 6)),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        if (name.Contains("257", StringComparison.Ordinal) || name == "indexed1-16")
            Assert.NotEqual(Opaque(input), expected);

        byte[] file = Encode(input, Width, Height, options);

        Assert.Equal(expected, Decoded(file, Width, Height));
    }

    [Theory]
    [InlineData(BmpDepth.Rgb24, false)]
    [InlineData(BmpDepth.Argb32, false)]
    [InlineData(BmpDepth.Rgb555, false)]
    [InlineData(BmpDepth.Rgb565, false)]
    [InlineData(BmpDepth.Indexed8, false)]
    [InlineData(BmpDepth.Indexed8, true)]
    [InlineData(BmpDepth.Indexed4, true)]
    [InlineData(BmpDepth.Indexed1, false)]
    public void An_Rgba8_frame_or_a_wider_stride_gives_the_same_bytes(BmpDepth depth, bool rle)
    {
        byte[] bgra = Image(Width, Height, WithAlpha);
        var options = new BmpEncoderOptions { Depth = depth, Rle = rle };
        byte[] expected = Encode(bgra, Width, Height, options);

        byte[] fromRgba = Encode([Frame(SwapRedAndBlue(bgra), Width, Height, PixelFormat.Rgba8)], options);

        const int stride = (Width * 4) + 12;
        var padded = new byte[stride * Height];
        Array.Fill(padded, (byte)0xA5);
        for (int y = 0; y < Height; y++)
            bgra.AsSpan(y * Width * 4, Width * 4).CopyTo(padded.AsSpan(y * stride));
        byte[] fromPadded = Encode(
            [new EncodeFrame(PixelBuffer.Wrap(padded, Width, Height, PixelFormat.Bgra8, stride))],
            options
        );

        Assert.Equal(expected, fromRgba);
        Assert.Equal(expected, fromPadded);
    }

    [Theory]
    [InlineData(BmpDepth.Auto, false, false, 40, 24, 0)]
    [InlineData(BmpDepth.Auto, true, false, 108, 32, 3)]
    [InlineData(BmpDepth.Rgb24, true, false, 40, 24, 0)]
    [InlineData(BmpDepth.Rgb555, false, false, 40, 16, 0)]
    [InlineData(BmpDepth.Rgb565, false, false, 40, 16, 3)]
    [InlineData(BmpDepth.Indexed8, false, false, 40, 8, 0)]
    [InlineData(BmpDepth.Indexed4, false, false, 40, 4, 0)]
    [InlineData(BmpDepth.Indexed1, false, false, 40, 1, 0)]
    [InlineData(BmpDepth.Argb32, false, false, 108, 32, 3)]
    [InlineData(BmpDepth.Auto, false, true, 124, 24, 0)]
    [InlineData(BmpDepth.Auto, true, true, 124, 32, 3)]
    [InlineData(BmpDepth.Rgb555, false, true, 124, 16, 0)]
    [InlineData(BmpDepth.Rgb565, false, true, 124, 16, 3)]
    [InlineData(BmpDepth.Indexed8, false, true, 124, 8, 0)]
    [InlineData(BmpDepth.Indexed1, false, true, 124, 1, 0)]
    public void Auto_picks_by_alpha_and_headers_follow_the_depth(
        BmpDepth depth,
        bool alpha,
        bool profile,
        int headerSize,
        int bits,
        int compression
    )
    {
        // Sixteen colours, so each indexed depth has a palette to count; one pixel of alpha 254 when asked.
        byte[] pixels = Image(Width, Height, (x, y) => Colour((x + (y * 3)) % 16));
        if (alpha)
            pixels[(((40 * Width) + 20) * 4) + 3] = 254;
        byte[]? icc = profile ? Profile(3000) : null;
        var options = new BmpEncoderOptions { Depth = depth, Metadata = icc is null ? null : new ImageMetadata(icc) };

        byte[] file = Encode(pixels, Width, Height, options);

        Assert.Equal((byte)'B', file[0]);
        Assert.Equal((byte)'M', file[1]);
        Assert.Equal((uint)file.Length, U32(file, 2));
        Assert.Equal(0u, U32(file, 6));
        Assert.Equal((uint)headerSize, U32(file, FileHeader));
        Assert.Equal(Width, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(FileHeader + 4)));
        Assert.Equal(Height, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(FileHeader + 8)));
        Assert.Equal(1, U16(file, FileHeader + 12));
        Assert.Equal(bits, U16(file, FileHeader + 14));
        Assert.Equal((uint)compression, U32(file, FileHeader + 16));

        int colours = bits switch
        {
            8 or 4 => 16,
            1 => 2,
            _ => 0,
        };
        Assert.Equal((uint)colours, U32(file, FileHeader + 32));
        int masksAfterHeader = headerSize == 40 && compression == 3 ? 12 : 0;
        int pixelOffset = FileHeader + headerSize + masksAfterHeader + (colours * 4);
        Assert.Equal((uint)pixelOffset, U32(file, 10));
        int pixelBytes = (((Width * bits) + 31) / 32) * 4 * Height;
        Assert.Equal((uint)pixelBytes, U32(file, FileHeader + 20));
        Assert.Equal(pixelOffset + pixelBytes + (icc?.Length ?? 0), file.Length);

        const int masks = FileHeader + 40;
        if (bits == 16 && compression == 3)
            Assert.Equal([0xF800u, 0x07E0u, 0x001Fu], new[] { U32(file, masks), U32(file, masks + 4), U32(file, masks + 8) });
        if (bits == 32)
        {
            uint[] stored = [U32(file, masks), U32(file, masks + 4), U32(file, masks + 8), U32(file, masks + 12)];
            Assert.Equal([0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF000000u], stored);
        }
        if (headerSize == 108)
            Assert.Equal(Srgb, U32(file, FileHeader + 56));
        if (icc is not null)
        {
            Assert.Equal(Embedded, U32(file, FileHeader + 56));
            Assert.Equal((uint)(pixelOffset + pixelBytes - FileHeader), U32(file, FileHeader + 112));
            Assert.Equal((uint)icc.Length, U32(file, FileHeader + 116));
            Assert.Equal(icc, file[^icc.Length..]);
        }
    }

    [Fact]
    public void Base_options_encode_as_the_defaults_with_their_metadata()
    {
        byte[] pixels = Image(Width, Height, WithAlpha);
        byte[] icc = Profile(64);

        byte[] plain = Encode([Frame(pixels, Width, Height)], new EncoderOptions { Metadata = new ImageMetadata(icc) });

        Assert.Equal(Encode(pixels, Width, Height, new BmpEncoderOptions { Metadata = new ImageMetadata(icc) }), plain);
        Assert.Equal(32, U16(plain, FileHeader + 14));
    }

    [Theory]
    [InlineData(BmpDepth.Auto, false)]
    [InlineData(BmpDepth.Rgb24, false)]
    [InlineData(BmpDepth.Argb32, false)]
    [InlineData(BmpDepth.Rgb555, false)]
    [InlineData(BmpDepth.Rgb565, false)]
    [InlineData(BmpDepth.Indexed8, false)]
    [InlineData(BmpDepth.Indexed8, true)]
    [InlineData(BmpDepth.Indexed4, true)]
    [InlineData(BmpDepth.Indexed1, false)]
    public void A_profile_round_trips(BmpDepth depth, bool rle)
    {
        // Black and white survive every depth.
        byte[] pixels = Image(Width, Height, (x, y) => ((x / 3) + y) % 2 == 0 ? 0xFF000000u : 0xFFFFFFFFu);
        byte[] icc = Profile(3000);
        var options = new BmpEncoderOptions
        {
            Depth = depth,
            Rle = rle,
            Metadata = new ImageMetadata(icc),
        };

        byte[] file = Encode(pixels, Width, Height, options);

        var sink = new MemoryPixelSink();
        ImageInfo decoded = Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);
        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);
        Assert.Equal(icc, decoded.IccProfile);
        Assert.Equal(icc, identified.IccProfile);
        Assert.Equal(icc, sink.Header!.IccProfile);
        Assert.Empty(decoded.Warnings);
        Assert.Equal(pixels, sink.Pixels);
    }

    [Fact]
    public void An_empty_profile_writes_none()
    {
        byte[] pixels = Image(Width, Height, Many);

        byte[] file = Encode(pixels, Width, Height, new BmpEncoderOptions { Metadata = new ImageMetadata([]) });

        Assert.Equal(Encode(pixels, Width, Height, new BmpEncoderOptions()), file);
    }

    // Walks a run-length stream; returns the pixels each row holds when its end-of-line code comes, and the offset
    // after the end-of-bitmap code.
    private static (List<int> Rows, int End) Walk(byte[] file, bool nibbles)
    {
        var rows = new List<int>();
        int position = (int)U32(file, 10);
        int x = 0;
        while (true)
        {
            byte count = file[position];
            byte value = file[position + 1];
            position += 2;
            if (count > 0)
            {
                x += count;
                continue;
            }
            if (value == 1)
                return (rows, position);
            Assert.NotEqual(2, value);
            if (value == 0)
            {
                rows.Add(x);
                x = 0;
                continue;
            }
            Assert.True(value >= 3, "an absolute run holds at least three pixels");
            int bytes = nibbles ? (value + 1) / 2 : value;
            position += bytes + (bytes & 1);
            x += value;
        }
    }

    [Theory]
    [InlineData(BmpDepth.Indexed4)]
    [InlineData(BmpDepth.Indexed8)]
    public void Rle_holds_no_delta_and_ends_rows_and_image(BmpDepth depth)
    {
        // A run, a pair and singles; pairs and a run; seven different pixels.
        int[] indices = [0, 0, 0, 0, 1, 2, 3, 1, 1, 2, 2, 3, 3, 3, 5, 4, 3, 2, 1, 0, 6];
        byte[] pixels = Image(7, 3, (x, y) => Colour(indices[(y * 7) + x]));

        byte[] file = Encode(pixels, 7, 3, new BmpEncoderOptions { Depth = depth, Rle = true });

        Assert.Equal(depth == BmpDepth.Indexed4 ? 2u : 1u, U32(file, FileHeader + 16));
        (List<int> rows, int end) = Walk(file, depth == BmpDepth.Indexed4);
        Assert.Equal([7, 7, 7], rows);
        Assert.Equal(file.Length, end);
        Assert.Equal([0, 1], file[^2..]);
        Assert.Equal([0, 0], file[^4..^2]);
        Assert.Equal((uint)(file.Length - (int)U32(file, 10)), U32(file, FileHeader + 20));
        Assert.Equal(pixels, Decoded(file, 7, 3));
    }

    [Theory]
    [InlineData(BmpDepth.Indexed4)]
    [InlineData(BmpDepth.Indexed8)]
    public void Rle_round_trips_long_runs_and_long_literals(BmpDepth depth)
    {
        const int width = 701;
        // From the top: a pattern of runs of one to five, pairs, a run that ends one pixel early, 701 pixels that
        // never repeat, and one run over the 255 a code holds.
        static int Index(int x, int y) =>
            y switch
            {
                0 => (x % 15) < 5 ? 1
                : (x % 15) < 6 ? 2
                : (x % 15) < 8 ? 3
                : (x % 15) < 11 ? 4
                : 5 + (x % 2),
                1 => (x / 2) % 16,
                2 => x == width - 1 ? 9 : 8,
                3 => ((x * 7) + (x / 16)) % 16,
                _ => 7,
            };
        byte[] pixels = Image(width, 5, (x, y) => Colour(Index(x, y)));

        byte[] file = Encode(pixels, width, 5, new BmpEncoderOptions { Depth = depth, Rle = true });

        (List<int> rows, int end) = Walk(file, depth == BmpDepth.Indexed4);
        Assert.Equal([width, width, width, width, width], rows);
        Assert.Equal(file.Length, end);
        Assert.Equal(pixels, Decoded(file, width, 5));
    }

    [Theory]
    [InlineData("depth-99")]
    [InlineData("depth-negative")]
    [InlineData("quantizer-9")]
    [InlineData("dither-9")]
    public void Options_refuse_undefined_values(string name)
    {
        Action build = name switch
        {
            "depth-99" => () => _ = new BmpEncoderOptions { Depth = (BmpDepth)99 },
            "depth-negative" => () => _ = new BmpEncoderOptions { Depth = (BmpDepth)(-1) },
            "quantizer-9" => () => _ = new BmpEncoderOptions { Quantizer = (PaletteQuantizer)9 },
            "dither-9" => () => _ = new BmpEncoderOptions { Dither = (PaletteDither)9 },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        Assert.Throws<ArgumentOutOfRangeException>(build);
    }

    [Fact]
    public void The_default_options_are_Auto_without_Rle()
    {
        var options = new BmpEncoderOptions();

        Assert.Equal(BmpDepth.Auto, options.Depth);
        Assert.Equal(0, (int)BmpDepth.Auto);
        Assert.False(options.Rle);
        Assert.Equal(PaletteQuantizer.MedianCut, options.Quantizer);
        Assert.Equal(PaletteDither.None, options.Dither);
        Assert.Null(options.Metadata);
        Assert.Equal(CodecCapabilities.Decode | CodecCapabilities.Encode, Codec.Capabilities);
        Assert.Equal([PixelFormat.Bgra8, PixelFormat.Rgba8], Codec.EncodeFormats);
    }

    [Theory]
    [InlineData("rle-rgb24")]
    [InlineData("rle-auto")]
    [InlineData("rle-indexed1")]
    [InlineData("rle-rgb555")]
    [InlineData("rle-rgb565")]
    [InlineData("rle-argb32")]
    [InlineData("gray8")]
    [InlineData("empty")]
    [InlineData("two-frames")]
    public void Refused_encodes_write_nothing(string name)
    {
        EncodeFrame frame = Frame(Image(4, 4, Many), 4, 4);
        EncodeFrame[] one = [frame];
        EncodeFrame[] gray = [new EncodeFrame(PixelBuffer.Wrap(new byte[16], 4, 4, PixelFormat.Gray8, 4))];
        (EncodeFrame[] frames, BmpEncoderOptions options) = name switch
        {
            "rle-rgb24" => (one, new BmpEncoderOptions { Depth = BmpDepth.Rgb24, Rle = true }),
            "rle-auto" => (one, new BmpEncoderOptions { Rle = true }),
            "rle-indexed1" => (one, new BmpEncoderOptions { Depth = BmpDepth.Indexed1, Rle = true }),
            "rle-rgb555" => (one, new BmpEncoderOptions { Depth = BmpDepth.Rgb555, Rle = true }),
            "rle-rgb565" => (one, new BmpEncoderOptions { Depth = BmpDepth.Rgb565, Rle = true }),
            "rle-argb32" => (one, new BmpEncoderOptions { Depth = BmpDepth.Argb32, Rle = true }),
            "gray8" => (gray, new BmpEncoderOptions()),
            "empty" => (Array.Empty<EncodeFrame>(), new BmpEncoderOptions()),
            "two-frames" => (new[] { frame, frame }, new BmpEncoderOptions()),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() => Codec.Encode(frames, output, options, default));

        Assert.Equal(0, output.Length);
    }

    // The caller may reuse or release a frame's buffer once the encoder asks for the next frame.
    [Fact]
    public void The_frame_is_read_before_the_next_one_is_asked_for()
    {
        byte[] pixels = Image(Width, Height, Many);
        static IEnumerable<EncodeFrame> Once(byte[] source)
        {
            byte[] copy = [.. source];
            using (PixelBuffer buffer = PixelBuffer.Wrap(copy, Width, Height, PixelFormat.Bgra8, Width * 4))
                yield return new EncodeFrame(buffer);
            Array.Clear(copy);
        }

        byte[] file = Encode(Once(pixels), new BmpEncoderOptions());

        Assert.Equal(pixels, Decoded(file, Width, Height));
    }

    [Theory]
    [InlineData(BmpDepth.Rgb24, false)]
    [InlineData(BmpDepth.Argb32, false)]
    [InlineData(BmpDepth.Indexed8, false)]
    [InlineData(BmpDepth.Indexed8, true)]
    public void Encoding_checks_cancellation_per_band(BmpDepth depth, bool rle)
    {
        byte[] pixels = Image(1, 600, (_, y) => Colour(y % 4));
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != CodecCheckpoints.BmpEncodeBand)
                return;
            seen.Add(position);
            cts.Cancel();
        };
        try
        {
            var options = new BmpEncoderOptions { Depth = depth, Rle = rle };
            Assert.ThrowsAny<OperationCanceledException>(() => Encode([Frame(pixels, 1, 600)], options, cts.Token));
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L], seen);
    }

    // The frames are advanced once more after the last band's check, so only the check before the first write sees a
    // cancel that arrives there.
    [Fact]
    public void A_cancel_after_the_last_band_writes_nothing()
    {
        byte[] pixels = Image(1, 4, (_, y) => Colour(y % 4));
        using var cts = new CancellationTokenSource();
        IEnumerable<EncodeFrame> Frames()
        {
            yield return Frame(pixels, 1, 4);
            cts.Cancel();
        }
        using var output = new MemoryStream();

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Encode(Frames(), output, new BmpEncoderOptions(), cts.Token));

        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void An_uncancelled_encode_checks_every_band()
    {
        byte[] pixels = Image(1, 600, (_, y) => Colour(y % 4));
        var seen = new List<long>();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint == CodecCheckpoints.BmpEncodeBand)
                seen.Add(position);
        };
        try
        {
            Encode(pixels, 1, 600, new BmpEncoderOptions());
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L, 256L, 512L], seen);
    }
}
