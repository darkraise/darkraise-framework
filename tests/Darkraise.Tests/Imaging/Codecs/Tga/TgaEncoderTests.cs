using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Bmp;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Tga;

public sealed class TgaEncoderTests
{
    private const int Width = 33;
    private const int Height = 65;
    private const int AlphaBits = 8;

    private static readonly TgaCodec Codec = new();

    // Multiplying by an odd number permutes 24 bits, so every k gives another colour.
    private static uint Colour(int k) => 0xFF000000u | ((uint)(k * 0x3B5F17) & 0xFFFFFF);

    private static uint Many(int x, int y) =>
        0xFF000000u
        | ((uint)((x * 7) + (y * 3)) & 0xFF) << 16
        | ((uint)((x * 5) ^ (y * 11)) & 0xFF) << 8
        | ((uint)(x + (y * 13)) & 0xFF);

    // Colour k at another alpha.
    private static uint Half(int k, uint alpha) => (Colour(k) & 0xFFFFFF) | alpha << 24;

    // The pixels of an image of this class's size count through `colours` values, row after row.
    private static int Cycle(int x, int y, int colours) => (x + (y * Width)) % colours;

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

    // Gray8 rows, or GrayAlpha8 rows of a gray byte and an alpha byte.
    private static byte[] Gray(int width, int height, bool alpha)
    {
        int size = alpha ? 2 : 1;
        var pixels = new byte[width * height * size];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int at = ((y * width) + x) * size;
            pixels[at] = (byte)((x * 7) + (y * 13));
            if (alpha)
                pixels[at + 1] = (byte)((x * 3) ^ (y * 5));
        }
        return pixels;
    }

    private static byte[] Opaque(byte[] bgra)
    {
        byte[] copy = [.. bgra];
        for (int i = 3; i < copy.Length; i += 4)
            copy[i] = 255;
        return copy;
    }

    // What TrueColor16 decodes to: the top five bits of each channel, widened as list T (h) widens them.
    private static byte[] FiveBits(byte[] bgra)
    {
        var pixels = new byte[bgra.Length];
        for (int i = 0; i < bgra.Length; i++)
            pixels[i] = i % 4 == 3 ? (byte)255 : (byte)((bgra[i] >> 3) * 255 / 31);
        return pixels;
    }

    private static EncodeFrame Frame(byte[] pixels, int width, int height, PixelFormat? format = null)
    {
        PixelFormat stored = format ?? PixelFormat.Bgra8;
        return new(PixelBuffer.Wrap(pixels, width, height, stored, stored.MinStride(0, width)));
    }

    private static byte[] Encode(IEnumerable<EncodeFrame> frames, EncoderOptions options, CancellationToken ct = default)
    {
        using var output = new MemoryStream();
        Codec.Encode(frames, output, options, ct);
        return output.ToArray();
    }

    // The decoded pixels of a file that decodes without a warning at the given size and format.
    private static byte[] Decoded(byte[] file, int width, int height, PixelFormat format)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);
        Assert.Empty(info.Warnings);
        Assert.Equal((width, height), (info.Width, info.Height));
        Assert.Equal(format, info.PixelFormat);
        return sink.Pixels;
    }

    private static int U16(byte[] file, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset));

    private static uint U32(byte[] file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset));

    // Where the pixel data ends: at the extension area when the footer names one, else at the footer.
    private static int PixelEnd(byte[] file)
    {
        int footer = file.Length - TgaFiles.FooterBytes;
        uint extension = U32(file, footer);
        return extension == 0 ? footer : (int)extension;
    }

    // The packets of a run-length file, in order: whether each is a run, and its pixels.
    private static List<(bool Run, int Count)> Packets(byte[] file)
    {
        Assert.InRange(file[2], 9, 11);
        int at = TgaFiles.HeaderBytes + (U16(file, 5) * ((file[7] + 7) / 8));
        int size = (file[16] + 7) / 8;
        int end = PixelEnd(file);
        var packets = new List<(bool, int)>();
        while (at < end)
        {
            bool run = (file[at] & 0x80) != 0;
            int count = (file[at] & 0x7F) + 1;
            packets.Add((run, count));
            at += 1 + ((run ? 1 : count) * size);
        }
        Assert.Equal(end, at);
        return packets;
    }

    // The input a kind takes, with alpha wherever its format has some.
    private static (byte[] Pixels, PixelFormat Format) Input(TgaKind kind, int width, int height) =>
        kind switch
        {
            TgaKind.Gray8 => (Gray(width, height, alpha: false), PixelFormat.Gray8),
            TgaKind.GrayAlpha16 => (Gray(width, height, alpha: true), PixelFormat.GrayAlpha8),
            _ => (Image(width, height, WithAlpha), PixelFormat.Bgra8),
        };

    // One case of the round trip: what is encoded, how, what the header must say and what a decode must give.
    private sealed record Case(byte[] Input, PixelFormat Format, TgaEncoderOptions Options, int Type, int Bits, byte[] Expected)
    {
        internal int MapBits { get; init; }

        // The colour map's length, where the case pins it.
        internal int? Colours { get; init; }

        internal PixelFormat Delivered =>
            Type != 3 ? PixelFormat.Bgra8
            : Bits == 8 ? PixelFormat.Gray8
            : PixelFormat.GrayAlpha8;
    }

    private static readonly string[] Names =
    [
        "auto-opaque",
        "auto-alpha",
        "auto-gray8",
        "auto-gray-alpha8",
        "truecolor16",
        "truecolor24-drops-alpha",
        "truecolor32-alpha",
        "truecolor32-opaque",
        "gray8",
        "gray-alpha16",
        "mapped-16-opaque",
        "mapped-200-one-alpha",
        "mapped-300-alpha",
        "mapped-400-rgba-of-200-rgb",
        "mapped-many-wu-diffused",
    ];

    private static Case CaseOf(string name)
    {
        byte[] many = Image(Width, Height, Many);
        byte[] alpha = Image(Width, Height, WithAlpha);
        byte[] gray = Gray(Width, Height, alpha: false);
        byte[] grayAlpha = Gray(Width, Height, alpha: true);
        byte[] sixteen = Image(Width, Height, (x, y) => Colour((x + (y * 3)) % 16));
        // Colour 5 is colour 4 at another alpha, so the map holds them apart only if it compares all four channels.
        byte[] oneAlpha = Image(Width, Height, (x, y) => Cycle(x, y, 200) == 5 ? Half(4, 0x40) : Colour(Cycle(x, y, 200)));
        byte[] tooMany = Image(
            Width,
            Height,
            (x, y) => Cycle(x, y, 300) % 2 == 0 ? Half(Cycle(x, y, 300), 0x80) : Colour(Cycle(x, y, 300))
        );
        byte[] twoAlphas = Image(
            Width,
            Height,
            (x, y) => Cycle(x, y, 400) >= 200 ? Half(Cycle(x, y, 400) - 200, 0x80) : Colour(Cycle(x, y, 400))
        );
        const PaletteQuantizer Median = PaletteQuantizer.MedianCut;
        const PaletteQuantizer Wu = PaletteQuantizer.Wu;
        const PaletteDither Diffused = PaletteDither.FloydSteinberg;
        PixelFormat bgra = PixelFormat.Bgra8;
        var mapped = new TgaEncoderOptions { Kind = TgaKind.ColorMapped8 };
        return name switch
        {
            "auto-opaque" => new Case(many, bgra, new TgaEncoderOptions(), 2, 24, many),
            "auto-alpha" => new Case(alpha, bgra, new TgaEncoderOptions(), 2, 32, alpha),
            "auto-gray8" => new Case(gray, PixelFormat.Gray8, new TgaEncoderOptions(), 3, 8, gray),
            "auto-gray-alpha8" => new Case(grayAlpha, PixelFormat.GrayAlpha8, new TgaEncoderOptions(), 3, 16, grayAlpha),
            "truecolor16" => new Case(alpha, bgra, new TgaEncoderOptions { Kind = TgaKind.TrueColor16 }, 2, 16, FiveBits(alpha)),
            "truecolor24-drops-alpha" => new Case(
                alpha,
                bgra,
                new TgaEncoderOptions { Kind = TgaKind.TrueColor24 },
                2,
                24,
                Opaque(alpha)
            ),
            "truecolor32-alpha" => new Case(alpha, bgra, new TgaEncoderOptions { Kind = TgaKind.TrueColor32 }, 2, 32, alpha),
            "truecolor32-opaque" => new Case(many, bgra, new TgaEncoderOptions { Kind = TgaKind.TrueColor32 }, 2, 32, many),
            "gray8" => new Case(gray, PixelFormat.Gray8, new TgaEncoderOptions { Kind = TgaKind.Gray8 }, 3, 8, gray),
            "gray-alpha16" => new Case(
                grayAlpha,
                PixelFormat.GrayAlpha8,
                new TgaEncoderOptions { Kind = TgaKind.GrayAlpha16 },
                3,
                16,
                grayAlpha
            ),
            "mapped-16-opaque" => new Case(sixteen, bgra, mapped, 1, 8, sixteen) { MapBits = 24, Colours = 16 },
            "mapped-200-one-alpha" => new Case(oneAlpha, bgra, mapped, 1, 8, oneAlpha) { MapBits = 32, Colours = 200 },
            "mapped-300-alpha" => new Case(
                tooMany,
                bgra,
                mapped,
                1,
                8,
                BmpEncoderTests.Reduced(tooMany, Width, Height, 256, Median, PaletteDither.None)
            )
            {
                MapBits = 24,
            },
            "mapped-400-rgba-of-200-rgb" => new Case(twoAlphas, bgra, mapped, 1, 8, Opaque(twoAlphas))
            {
                MapBits = 24,
                Colours = 200,
            },
            "mapped-many-wu-diffused" => new Case(
                many,
                bgra,
                mapped with
                {
                    Quantizer = Wu,
                    Dither = Diffused,
                },
                1,
                8,
                BmpEncoderTests.Reduced(many, Width, Height, 256, Wu, Diffused)
            )
            {
                MapBits = 24,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
    }

    public static IEnumerable<TheoryDataRow<string, bool, bool>> Kinds() =>
        from name in Names
        from rle in new[] { false, true }
        from bottomUp in new[] { false, true }
        select new TheoryDataRow<string, bool, bool>(name, rle, bottomUp);

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Each_kind_decodes_back(string name, bool rle, bool bottomUp)
    {
        Case c = CaseOf(name);
        if (name is "mapped-300-alpha" or "mapped-many-wu-diffused")
            Assert.NotEqual(Opaque(c.Input), c.Expected);
        TgaEncoderOptions options = c.Options with { Rle = rle, BottomUp = bottomUp };

        byte[] file = Encode([Frame(c.Input, Width, Height, c.Format)], options);

        Assert.Equal(0, file[0]);
        Assert.Equal(c.MapBits == 0 ? 0 : 1, file[1]);
        Assert.Equal(c.Type + (rle ? 8 : 0), file[2]);
        Assert.Equal(0, U16(file, 3));
        Assert.Equal(c.MapBits, file[7]);
        if (c.MapBits == 0)
            Assert.Equal(0, U16(file, 5));
        else
            Assert.InRange(U16(file, 5), c.Colours ?? 2, c.Colours ?? 256);
        Assert.Equal((0, 0), (U16(file, 8), U16(file, 10)));
        Assert.Equal((Width, Height), (U16(file, 12), U16(file, 14)));
        Assert.Equal(c.Bits, file[16]);
        // The attribute bits count a pixel's stored alpha; the origin is top-left unless the rows are bottom-up.
        int attributes = (c.Type, c.Bits) is (2, 32) or (3, 16) ? AlphaBits : 0;
        Assert.Equal((bottomUp ? TgaFiles.BottomLeft : TgaFiles.TopLeft) | attributes, file[17]);
        Assert.Equal(c.Expected, Decoded(file, Width, Height, c.Delivered));
    }

    [Theory]
    [InlineData("truecolor24")]
    [InlineData("truecolor24-bottom-up")]
    [InlineData("truecolor24-rle")]
    [InlineData("truecolor32")]
    [InlineData("truecolor16")]
    [InlineData("gray8-rle")]
    [InlineData("gray-alpha16")]
    [InlineData("mapped-rle")]
    [InlineData("mapped-alpha")]
    public void Small_images_are_these_bytes(string name)
    {
        // 0xAARRGGBB, and the same colour as a file stores it.
        const uint A = 0xFF102030,
            B = 0x80405060,
            C = 0xFF708090,
            D = 0x00A0B0C0;
        byte[] a = [0x30, 0x20, 0x10],
            b = [0x60, 0x50, 0x40],
            c = [0x90, 0x80, 0x70],
            d = [0xC0, 0xB0, 0xA0];
        byte[] square = Image(2, 2, (x, y) => new[] { A, B, C, D }[(y * 2) + x]);
        const int Top = TgaFiles.TopLeft;
        (EncodeFrame frame, TgaEncoderOptions options, byte[] expected) = name switch
        {
            "truecolor24" => (
                Frame(square, 2, 2),
                new TgaEncoderOptions { Kind = TgaKind.TrueColor24 },
                TgaFiles.WithFooter(TgaFiles.Build(2, 2, 2, 24, [.. a, .. b, .. c, .. d]))
            ),
            "truecolor24-bottom-up" => (
                Frame(square, 2, 2),
                new TgaEncoderOptions { Kind = TgaKind.TrueColor24, BottomUp = true },
                TgaFiles.WithFooter(TgaFiles.Build(2, 2, 2, 24, [.. c, .. d, .. a, .. b], TgaFiles.BottomLeft))
            ),
            // Two equal pixels are a run; the two that differ are one raw packet.
            "truecolor24-rle" => (
                Frame(Image(4, 1, (x, _) => new[] { A, A, B, C }[x]), 4, 1),
                new TgaEncoderOptions { Kind = TgaKind.TrueColor24, Rle = true },
                TgaFiles.WithFooter(TgaFiles.Build(10, 4, 1, 24, [.. TgaFiles.Run(2, a), .. TgaFiles.Raw(2, [.. b, .. c])]))
            ),
            "truecolor32" => (
                Frame(square, 2, 2),
                new TgaEncoderOptions { Kind = TgaKind.TrueColor32 },
                TgaFiles.WithFooter(
                    TgaFiles.Build(2, 2, 2, 32, [.. a, 0xFF, .. b, 0x80, .. c, 0xFF, .. d, 0x00], Top | AlphaBits),
                    attributes: 3
                )
            ),
            // Five bits a channel with red on top and the sixteenth bit clear: A is 2, 4, 6 and B is 8, 10, 12.
            "truecolor16" => (
                Frame(Image(2, 1, (x, _) => x == 0 ? A : B), 2, 1),
                new TgaEncoderOptions { Kind = TgaKind.TrueColor16 },
                TgaFiles.WithFooter(TgaFiles.Build(2, 2, 1, 16, [0x86, 0x08, 0x4C, 0x21]))
            ),
            // A run of one-byte pixels saves nothing under three pixels.
            "gray8-rle" => (
                Frame([7, 7, 9, 9, 9], 5, 1, PixelFormat.Gray8),
                new TgaEncoderOptions { Rle = true },
                TgaFiles.WithFooter(TgaFiles.Build(11, 5, 1, 8, [.. TgaFiles.Raw(2, 7, 7), .. TgaFiles.Run(3, 9)]))
            ),
            "gray-alpha16" => (
                Frame([10, 255, 20, 128], 2, 1, PixelFormat.GrayAlpha8),
                new TgaEncoderOptions(),
                TgaFiles.WithFooter(TgaFiles.Build(3, 2, 1, 16, [10, 255, 20, 128], Top | AlphaBits), attributes: 3)
            ),
            // The map holds the colours in order of first appearance.
            "mapped-rle" => (
                Frame(Image(4, 1, (x, _) => new[] { C, C, C, A }[x]), 4, 1),
                new TgaEncoderOptions { Kind = TgaKind.ColorMapped8, Rle = true },
                TgaFiles.WithFooter(
                    TgaFiles.Build(
                        9,
                        4,
                        1,
                        8,
                        [.. TgaFiles.Run(3, 0), .. TgaFiles.Raw(1, 1)],
                        map: new TgaFiles.Map(0, 24, [.. c, .. a])
                    )
                )
            ),
            "mapped-alpha" => (
                Frame(Image(2, 1, (x, _) => x == 0 ? B : A), 2, 1),
                new TgaEncoderOptions { Kind = TgaKind.ColorMapped8 },
                TgaFiles.WithFooter(TgaFiles.Build(1, 2, 1, 8, [0, 1], map: new TgaFiles.Map(0, 32, [.. b, 0x80, .. a, 0xFF])))
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        Assert.Equal(expected, Encode([frame], options));
    }

    [Theory]
    [InlineData(TgaKind.Auto, false)]
    [InlineData(TgaKind.TrueColor16, false)]
    [InlineData(TgaKind.TrueColor24, true)]
    [InlineData(TgaKind.TrueColor32, true)]
    [InlineData(TgaKind.Gray8, true)]
    [InlineData(TgaKind.GrayAlpha16, false)]
    [InlineData(TgaKind.ColorMapped8, true)]
    public void An_Rgba8_frame_or_a_wider_stride_gives_the_same_bytes(TgaKind kind, bool rle)
    {
        (byte[] pixels, PixelFormat format) = Input(kind, Width, Height);
        var options = new TgaEncoderOptions { Kind = kind, Rle = rle };
        byte[] file = Encode([Frame(pixels, Width, Height, format)], options);

        int rowBytes = format.MinStride(0, Width);
        int stride = rowBytes + 12;
        var padded = new byte[stride * Height];
        Array.Fill(padded, (byte)0xA5);
        for (int y = 0; y < Height; y++)
            pixels.AsSpan(y * rowBytes, rowBytes).CopyTo(padded.AsSpan(y * stride));
        using PixelBuffer wide = PixelBuffer.Wrap(padded, Width, Height, format, stride);
        Assert.Equal(file, Encode([new EncodeFrame(wide)], options));

        if (format != PixelFormat.Bgra8)
            return;
        byte[] rgba = [.. pixels];
        for (int i = 0; i < rgba.Length; i += 4)
            (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
        Assert.Equal(file, Encode([Frame(rgba, Width, Height, PixelFormat.Rgba8)], options));
    }

    [Fact]
    public void Auto_stores_alpha_for_one_pixel_that_has_some()
    {
        byte[] pixels = Image(Width, Height, Many);
        pixels[^1] = 254;

        byte[] file = Encode([Frame(pixels, Width, Height)], new TgaEncoderOptions());

        Assert.Equal(32, file[16]);
        Assert.Equal(pixels, Decoded(file, Width, Height, PixelFormat.Bgra8));
    }

    [Fact]
    public void Rle_packets_stay_inside_rows()
    {
        byte[] pixels = Image(300, 2, (_, _) => Colour(3));

        byte[] file = Encode([Frame(pixels, 300, 2)], new TgaEncoderOptions { Rle = true });

        (bool Run, int Count)[] row = [(true, 128), (true, 128), (true, 44)];
        (bool Run, int Count)[] expected = [.. row, .. row];
        Assert.Equal(expected, Packets(file).ToArray());
        Assert.Equal(pixels, Decoded(file, 300, 2, PixelFormat.Bgra8));
    }

    // Each row ends on the value the next one starts with, and holds a run and a stretch without one, both longer
    // than a packet.
    [Theory]
    [InlineData(TgaKind.TrueColor24)]
    [InlineData(TgaKind.TrueColor32)]
    [InlineData(TgaKind.Gray8)]
    [InlineData(TgaKind.GrayAlpha16)]
    [InlineData(TgaKind.ColorMapped8)]
    public void Rle_mixes_run_and_raw_packets_inside_rows(TgaKind kind)
    {
        const int Wide = 300;
        const int Rows = 3;
        static int Shape(int x, int y) =>
            y switch
            {
                0 => x < 140 ? 1 + (x % 2) : 3,
                1 => x < 150 ? 3
                : x < 298 ? 4 + (x % 3)
                : 7,
                _ => x < 130 ? 7 : x % 5,
            };
        byte[] pixels;
        PixelFormat format;
        if (kind is TgaKind.Gray8 or TgaKind.GrayAlpha16)
        {
            int size = kind == TgaKind.Gray8 ? 1 : 2;
            format = size == 1 ? PixelFormat.Gray8 : PixelFormat.GrayAlpha8;
            pixels = new byte[Wide * Rows * size];
            for (int i = 0; i < Wide * Rows; i++)
            {
                int shape = Shape(i % Wide, i / Wide);
                pixels[i * size] = (byte)(shape * 30);
                if (size == 2)
                    pixels[(i * size) + 1] = (byte)(255 - shape);
            }
        }
        else
        {
            format = PixelFormat.Bgra8;
            pixels = Image(Wide, Rows, (x, y) => Colour(Shape(x, y)) & (Shape(x, y) == 2 ? 0x7FFFFFFFu : 0xFFFFFFFFu));
        }

        byte[] file = Encode([Frame(pixels, Wide, Rows, format)], new TgaEncoderOptions { Kind = kind, Rle = true });

        List<(bool Run, int Count)> packets = Packets(file);
        Assert.All(packets, packet => Assert.InRange(packet.Count, 1, 128));
        Assert.Contains(packets, packet => packet.Run && packet.Count == 128);
        Assert.Contains(packets, packet => !packet.Run && packet.Count == 128);
        var ends = new List<int>();
        int done = 0;
        foreach ((bool _, int count) in packets)
            ends.Add(done += count);
        Assert.Contains(Wide, ends);
        Assert.Contains(2 * Wide, ends);
        Assert.Equal(3 * Wide, ends[^1]);
        byte[] expected = kind == TgaKind.TrueColor24 ? Opaque(pixels) : pixels;
        Assert.Equal(expected, Decoded(file, Wide, Rows, format));
    }

    [Theory]
    [InlineData(TgaKind.Auto, false, true)]
    [InlineData(TgaKind.Auto, true, true)]
    [InlineData(TgaKind.TrueColor16, false, false)]
    [InlineData(TgaKind.TrueColor24, true, false)]
    [InlineData(TgaKind.TrueColor32, false, true)]
    [InlineData(TgaKind.TrueColor32, true, true)]
    [InlineData(TgaKind.Gray8, true, false)]
    [InlineData(TgaKind.GrayAlpha16, false, true)]
    [InlineData(TgaKind.GrayAlpha16, true, true)]
    [InlineData(TgaKind.ColorMapped8, false, false)]
    [InlineData(TgaKind.ColorMapped8, true, false)]
    public void Every_file_ends_with_a_footer(TgaKind kind, bool rle, bool extension)
    {
        (byte[] pixels, PixelFormat format) = Input(kind, Width, Height);
        // The 200 colours of this map have alpha, and a colour-mapped file still has no extension area.
        if (kind == TgaKind.ColorMapped8)
            pixels = Image(Width, Height, (x, y) => Colour((x + (y * Width)) % 200) & 0x80FFFFFFu);

        byte[] file = Encode([Frame(pixels, Width, Height, format)], new TgaEncoderOptions { Kind = kind, Rle = rle });

        int footer = file.Length - TgaFiles.FooterBytes;
        Assert.Equal(0u, U32(file, footer + 4));
        Assert.Equal("TRUEVISION-XFILE.\0"u8.ToArray(), file[(footer + 8)..]);
        int area = (int)U32(file, footer);
        if (!extension)
        {
            Assert.Equal(0, area);
            if (!rle)
            {
                int map = U16(file, 5) * ((file[7] + 7) / 8);
                Assert.Equal(TgaFiles.HeaderBytes + map + (Width * Height * ((file[16] + 7) / 8)), footer);
            }
            return;
        }
        Assert.Equal(footer - TgaFiles.ExtensionBytes, area);
        var expected = new byte[TgaFiles.ExtensionBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(expected, TgaFiles.ExtensionBytes);
        expected[494] = 3;
        Assert.Equal(expected, file[area..footer]);
    }

    [Theory]
    [InlineData("gray8-of-bgra")]
    [InlineData("gray8-of-gray-alpha8")]
    [InlineData("gray-alpha16-of-bgra")]
    [InlineData("gray-alpha16-of-gray8")]
    [InlineData("truecolor16-of-gray8")]
    [InlineData("truecolor24-of-gray8")]
    [InlineData("truecolor32-of-gray-alpha8")]
    [InlineData("mapped-of-gray8")]
    [InlineData("gray16-frame")]
    [InlineData("rgb8-frame")]
    [InlineData("too-wide")]
    [InlineData("empty")]
    [InlineData("two-frames")]
    public void Refused_encodes_write_nothing(string name)
    {
        EncodeFrame colour = Frame(Image(4, 4, Many), 4, 4);
        EncodeFrame gray = Frame(Gray(4, 4, alpha: false), 4, 4, PixelFormat.Gray8);
        EncodeFrame grayAlpha = Frame(Gray(4, 4, alpha: true), 4, 4, PixelFormat.GrayAlpha8);
        (EncodeFrame[] Frames, TgaKind Kind) refused = name switch
        {
            "gray8-of-bgra" => ([colour], TgaKind.Gray8),
            "gray8-of-gray-alpha8" => ([grayAlpha], TgaKind.Gray8),
            "gray-alpha16-of-bgra" => ([colour], TgaKind.GrayAlpha16),
            "gray-alpha16-of-gray8" => ([gray], TgaKind.GrayAlpha16),
            "truecolor16-of-gray8" => ([gray], TgaKind.TrueColor16),
            "truecolor24-of-gray8" => ([gray], TgaKind.TrueColor24),
            "truecolor32-of-gray-alpha8" => ([grayAlpha], TgaKind.TrueColor32),
            "mapped-of-gray8" => ([gray], TgaKind.ColorMapped8),
            "gray16-frame" => ([Frame(new byte[32], 4, 4, PixelFormat.Gray16)], TgaKind.Auto),
            "rgb8-frame" => ([Frame(new byte[48], 4, 4, PixelFormat.Rgb8)], TgaKind.Auto),
            "too-wide" => ([Frame(new byte[65536], 65536, 1, PixelFormat.Gray8)], TgaKind.Auto),
            "empty" => ([], TgaKind.Auto),
            "two-frames" => ([colour, colour], TgaKind.Auto),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() =>
            Codec.Encode(refused.Frames, output, new TgaEncoderOptions { Kind = refused.Kind }, default)
        );

        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData("kind-99")]
    [InlineData("kind-negative")]
    [InlineData("quantizer-9")]
    [InlineData("dither-9")]
    public void Options_refuse_undefined_values(string name)
    {
        Func<TgaEncoderOptions> create = name switch
        {
            "kind-99" => () => new TgaEncoderOptions { Kind = (TgaKind)99 },
            "kind-negative" => () => new TgaEncoderOptions { Kind = (TgaKind)(-1) },
            "quantizer-9" => () => new TgaEncoderOptions { Quantizer = (PaletteQuantizer)9 },
            "dither-9" => () => new TgaEncoderOptions { Dither = (PaletteDither)9 },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => create());
    }

    [Fact]
    public void The_codec_encodes_with_Auto_top_down_and_no_Rle_by_default()
    {
        var options = new TgaEncoderOptions();
        Assert.Equal(TgaKind.Auto, options.Kind);
        Assert.Equal(0, (int)TgaKind.Auto);
        Assert.False(options.Rle);
        Assert.False(options.BottomUp);
        Assert.Equal(PaletteQuantizer.MedianCut, options.Quantizer);
        Assert.Equal(PaletteDither.None, options.Dither);
        TgaKind[] kinds =
        [
            TgaKind.Auto,
            TgaKind.TrueColor16,
            TgaKind.TrueColor24,
            TgaKind.TrueColor32,
            TgaKind.Gray8,
            TgaKind.GrayAlpha16,
            TgaKind.ColorMapped8,
        ];
        Assert.Equal(kinds, Enum.GetValues<TgaKind>());
        Assert.Equal(CodecCapabilities.Decode | CodecCapabilities.Encode, Codec.Capabilities);
        PixelFormat[] formats = [PixelFormat.Bgra8, PixelFormat.Rgba8, PixelFormat.Gray8, PixelFormat.GrayAlpha8];
        Assert.Equal(formats, Codec.EncodeFormats.ToArray());

        byte[] pixels = Image(Width, Height, WithAlpha);
        Assert.Equal(
            Encode([Frame(pixels, Width, Height)], options),
            Encode([Frame(pixels, Width, Height)], new EncoderOptions())
        );
    }

    // The caller may reuse or release a frame's buffer once the encoder asks for the next frame.
    [Fact]
    public void The_frame_is_read_before_the_next_one_is_asked_for()
    {
        byte[] pixels = Image(Width, Height, WithAlpha);
        static IEnumerable<EncodeFrame> Once(byte[] source)
        {
            byte[] copy = [.. source];
            using (PixelBuffer buffer = PixelBuffer.Wrap(copy, Width, Height, PixelFormat.Bgra8, Width * 4))
                yield return new EncodeFrame(buffer);
            Array.Clear(copy);
        }

        byte[] file = Encode(Once(pixels), new TgaEncoderOptions());

        Assert.Equal(pixels, Decoded(file, Width, Height, PixelFormat.Bgra8));
    }

    [Theory]
    [InlineData(TgaKind.Auto, false)]
    [InlineData(TgaKind.TrueColor16, true)]
    [InlineData(TgaKind.TrueColor32, true)]
    [InlineData(TgaKind.Gray8, false)]
    [InlineData(TgaKind.GrayAlpha16, true)]
    [InlineData(TgaKind.ColorMapped8, false)]
    [InlineData(TgaKind.ColorMapped8, true)]
    public void Encoding_checks_cancellation_per_band(TgaKind kind, bool rle)
    {
        (byte[] pixels, PixelFormat format) = Input(kind, 1, 600);
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        using var output = new MemoryStream();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != CodecCheckpoints.TgaEncodeBand)
                return;
            seen.Add(position);
            cts.Cancel();
        };
        try
        {
            var options = new TgaEncoderOptions { Kind = kind, Rle = rle };
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.Encode([Frame(pixels, 1, 600, format)], output, options, cts.Token)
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
            if (checkpoint == CodecCheckpoints.TgaEncodeBand)
                cts.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.Encode([Frame(Image(4, 4, Many), 4, 4)], output, new TgaEncoderOptions(), cts.Token)
            );
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_uncancelled_encode_checks_every_band(bool bottomUp)
    {
        var seen = new List<long>();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint == CodecCheckpoints.TgaEncodeBand)
                seen.Add(position);
        };
        try
        {
            Encode([Frame(Image(1, 600, Many), 1, 600)], new TgaEncoderOptions { BottomUp = bottomUp });
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L, 256L, 512L], seen);
    }
}
