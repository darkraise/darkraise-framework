using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifPaletteBuilderTests
{
    private static readonly PaletteQuantizer[] Quantizers = [PaletteQuantizer.MedianCut, PaletteQuantizer.Wu];

    // Builds a whole straight BGRA8 image as one frame: every pixel drawn, a transparent entry when a pixel is below
    // alpha 128.
    internal static GifIndexedFrame BuildWhole(byte[] bgraStraight, SizeI size, PaletteDither dither)
    {
        var pixels = new uint[size.Width * size.Height];
        bool anyTransparent = false;
        for (int i = 0; i < pixels.Length; i++)
        {
            int o = i * 4;
            if (bgraStraight[o + 3] < 128)
            {
                anyTransparent = true;
                continue;
            }
            pixels[i] = 0xFF00_0000u | ((uint)bgraStraight[o + 2] << 16) | ((uint)bgraStraight[o + 1] << 8) | bgraStraight[o];
        }
        return Build(pixels, size.Width, size.Height, anyTransparent, new GifEncoderOptions { Dither = dither });
    }

    private static GifIndexedFrame Build(
        uint[] pixels,
        int width,
        int height,
        bool needsTransparent,
        GifEncoderOptions options,
        GifReduction? shared = null,
        int originX = 0,
        int originY = 0,
        CancellationToken cancellationToken = default
    ) =>
        GifPaletteBuilder.Build(
            pixels,
            width,
            height,
            Enumerable.Repeat(true, pixels.Length).ToArray(),
            needsTransparent,
            options,
            shared,
            originX,
            originY,
            cancellationToken
        );

    private static uint Opaque(int r, int g, int b) => 0xFF00_0000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b;

    // Colour k of a sequence of distinct opaque colours.
    private static uint Distinct(int k) => Opaque(k & 0xFF, (k >> 8) * 37 & 0xFF, (k * 7) & 0xFF);

    private static uint ReadBack(GifIndexedFrame frame, int index) =>
        index == frame.TransparentIndex
            ? 0
            : Opaque(frame.Table[index * 3], frame.Table[(index * 3) + 1], frame.Table[(index * 3) + 2]);

    public static TheoryData<PaletteQuantizer, PaletteDither> QuantizersAndDithers()
    {
        var data = new TheoryData<PaletteQuantizer, PaletteDither>();
        foreach (PaletteQuantizer kind in Quantizers)
        {
            foreach (PaletteDither dither in new[] { PaletteDither.None, PaletteDither.FloydSteinberg, PaletteDither.Ordered })
                data.Add(kind, dither);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(QuantizersAndDithers))]
    public void Exact_path_keeps_every_colour(PaletteQuantizer kind, PaletteDither dither)
    {
        // 200 colours, 3 transparent pixels, then the 200 colours again in reverse order.
        var pixels = new uint[403];
        for (int i = 0; i < 200; i++)
        {
            pixels[i] = Distinct(i);
            pixels[402 - i] = Distinct(i);
        }

        GifIndexedFrame frame = Build(pixels, 31, 13, false, new GifEncoderOptions { Quantizer = kind, Dither = dither });

        Assert.True(frame.Exact);
        Assert.Equal(201, frame.TableEntries);
        Assert.Equal(200, frame.TransparentIndex);
        for (int e = 0; e < 200; e++)
            Assert.Equal(Distinct(e), ReadBack(frame, e));
        for (int i = 0; i < pixels.Length; i++)
            Assert.Equal(pixels[i], ReadBack(frame, frame.Indices[i]));
    }

    [Theory]
    [InlineData(255, false, 255, true)]
    [InlineData(256, false, 256, true)]
    [InlineData(257, false, 256, false)]
    [InlineData(256, true, 256, false)]
    public void Colour_boundaries(int colours, bool transparentPixel, int tableEntries, bool exact)
    {
        int count = colours + (transparentPixel ? 1 : 0);
        var pixels = new uint[count];
        for (int i = 0; i < colours; i++)
            pixels[i] = Distinct(i);

        GifIndexedFrame frame = Build(pixels, count, 1, false, new GifEncoderOptions());

        Assert.Equal(exact, frame.Exact);
        Assert.Equal(tableEntries, frame.TableEntries);
        Assert.Equal(transparentPixel ? 255 : -1, frame.TransparentIndex);
        if (exact)
        {
            for (int i = 0; i < colours; i++)
                Assert.Equal(Distinct(i), ReadBack(frame, frame.Indices[i]));
        }
        if (transparentPixel)
            Assert.Equal(255, frame.Indices[^1]);
    }

    public static TheoryData<PaletteQuantizer, int> QuantizersAndMaxColors()
    {
        var data = new TheoryData<PaletteQuantizer, int>();
        foreach (PaletteQuantizer kind in Quantizers)
        {
            foreach (int max in new[] { 256, 16, 2 })
                data.Add(kind, max);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(QuantizersAndMaxColors))]
    public void Max_colors_counts_the_transparent_entry(PaletteQuantizer kind, int maxColors)
    {
        // 4,096 colours on a 64 x 65 frame whose last row is transparent.
        var pixels = new uint[64 * 65];
        for (int i = 0; i < 4096; i++)
            pixels[i] = Opaque((i >> 8) * 17, ((i >> 4) & 15) * 17, (i & 15) * 17);

        GifIndexedFrame frame = Build(pixels, 64, 65, false, new GifEncoderOptions { Quantizer = kind, MaxColors = maxColors });

        Assert.False(frame.Exact);
        Assert.True(frame.TableEntries <= maxColors, $"{frame.TableEntries} entries");
        Assert.Equal(frame.TableEntries - 1, frame.TransparentIndex);
        Assert.True(frame.Indices.Distinct().Count() <= maxColors);
        Assert.All(frame.Indices.AsSpan(4096).ToArray(), i => Assert.Equal(frame.TransparentIndex, i));
        Assert.DoesNotContain((byte)frame.TransparentIndex, frame.Indices.AsSpan(0, 4096).ToArray());
    }

    [Theory]
    [InlineData(3, 4, 2)]
    [InlineData(1, 2, 2)]
    [InlineData(129, 256, 8)]
    public void Table_is_padded_to_a_power_of_two(int colours, int tableSize, int minimumCodeSize)
    {
        var pixels = new uint[colours];
        for (int i = 0; i < colours; i++)
            pixels[i] = Opaque(255, i, 255 - i);

        GifIndexedFrame frame = Build(pixels, colours, 1, false, new GifEncoderOptions());

        Assert.Equal(colours, frame.TableEntries);
        Assert.Equal(tableSize * 3, frame.Table.Length);
        Assert.All(frame.Table.AsSpan(colours * 3).ToArray(), b => Assert.Equal(0, b));
        Assert.Equal(minimumCodeSize, frame.MinimumCodeSize);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 5)]
    public void Ordered_dither_follows_the_formula(int originX, int originY)
    {
        // The standard 8 x 8 Bayer matrix, row y, column x.
        int[,] bayer =
        {
            { 0, 32, 8, 40, 2, 34, 10, 42 },
            { 48, 16, 56, 24, 50, 18, 58, 26 },
            { 12, 44, 4, 36, 14, 46, 6, 38 },
            { 60, 28, 52, 20, 62, 30, 54, 22 },
            { 3, 35, 11, 43, 1, 33, 9, 41 },
            { 51, 19, 59, 27, 49, 17, 57, 25 },
            { 15, 47, 7, 39, 13, 45, 5, 37 },
            { 63, 31, 55, 23, 61, 29, 53, 21 },
        };
        var pixels = new uint[64];
        var expected = new byte[64];
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                int v = 4 * (x + (8 * y));
                pixels[(y * 8) + x] = Opaque(v, v, v);
                // Two entries: L = 2 levels, s = 255.
                int offset = ((2 * bayer[(originY + y) % 8, (originX + x) % 8]) - 63) * 255 / 128;
                int c = Math.Clamp(v + offset, 0, 255);
                expected[(y * 8) + x] = (byte)(c >= 128 ? 1 : 0);
            }
        }
        var blackAndWhite = new GifReduction(
            [0, 0, 0, 255, 255, 255],
            2,
            new Dictionary<uint, byte> { [Opaque(0, 0, 0)] = 0, [Opaque(255, 255, 255)] = 1 }
        );

        GifIndexedFrame frame = Build(
            pixels,
            8,
            8,
            false,
            new GifEncoderOptions { Dither = PaletteDither.Ordered },
            blackAndWhite,
            originX,
            originY
        );

        Assert.False(frame.Exact);
        Assert.Equal(expected, frame.Indices);
    }

    [Theory]
    [InlineData(PaletteDither.FloydSteinberg)]
    [InlineData(PaletteDither.Ordered)]
    public void Dithers_are_deterministic_and_spare_transparency(PaletteDither dither)
    {
        var pixels = new uint[64 * 64];
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
                pixels[(y * 64) + x] = (x + y) % 9 == 0 ? 0 : Opaque(x * 4, y * 4, (x + y) * 2);
        }
        var options = new GifEncoderOptions { MaxColors = 16, Dither = dither };

        GifIndexedFrame plain = Build(pixels, 64, 64, false, options with { Dither = PaletteDither.None });
        GifIndexedFrame first = Build(pixels, 64, 64, false, options);
        GifIndexedFrame second = Build(pixels, 64, 64, false, options);

        Assert.NotEqual(plain.Indices, first.Indices);
        Assert.Equal(first.Indices, second.Indices);
        Assert.Equal(first.Table, second.Table);
        Assert.Equal(plain.Table, first.Table);
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i] == 0)
                Assert.Equal(first.TransparentIndex, first.Indices[i]);
            else
                Assert.NotEqual(first.TransparentIndex, first.Indices[i]);
        }
    }

    [Fact]
    public void Rows_check_cancellation()
    {
        var pixels = new uint[4 * 600];
        Array.Fill(pixels, Opaque(1, 2, 3));
        var rows = new List<long>();
        try
        {
            GifCheckpoints.Hook = (point, value) =>
            {
                if (point == GifCheckpoint.EncodeRows)
                    rows.Add(value);
            };
            Build(pixels, 4, 600, false, new GifEncoderOptions());
            Assert.Equal([0L, 256L, 512L], rows);

            rows.Clear();
            using var source = new CancellationTokenSource();
            GifCheckpoints.Hook = (point, value) =>
            {
                if (point != GifCheckpoint.EncodeRows)
                    return;
                rows.Add(value);
                source.Cancel();
            };
            Assert.Throws<OperationCanceledException>(() =>
                Build(pixels, 4, 600, false, new GifEncoderOptions(), cancellationToken: source.Token)
            );
            Assert.Equal([0L], rows);
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
    }
}
