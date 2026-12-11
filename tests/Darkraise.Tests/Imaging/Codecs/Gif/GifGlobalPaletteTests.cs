using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifGlobalPaletteTests
{
    private delegate (int B, int G, int R, int A) Pixel(int x, int y);

    private static readonly (int, int, int, int) Clear = (0, 0, 0, 0);

    private static byte[] Frame(int w, int h, Pixel pixel)
    {
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var (b, g, r, a) = pixel(x, y);
                int o = ((y * w) + x) * 4;
                (bytes[o], bytes[o + 1], bytes[o + 2], bytes[o + 3]) = ((byte)b, (byte)g, (byte)r, (byte)a);
            }
        }
        return bytes;
    }

    private static IEnumerable<EncodeFrame> Wrap(int w, int h, byte[][] frames) =>
        frames.Select(f => new EncodeFrame(PixelBuffer.Wrap(f, w, h, PixelFormat.Bgra8, w * 4), TimeSpan.FromMilliseconds(40)));

    private static byte[] Encode(int w, int h, byte[][] frames, GifEncoderOptions options)
    {
        using var output = new MemoryStream();
        new GifCodec().Encode(Wrap(w, h, frames), output, options, CancellationToken.None);
        return output.ToArray();
    }

    // Alpha below 128 reads back as (0, 0, 0, 0), anything else as opaque.
    private static byte[] Thresholded(byte[] frame)
    {
        var expected = new byte[frame.Length];
        for (int o = 0; o < frame.Length; o += 4)
        {
            if (frame[o + 3] >= 128)
                (expected[o], expected[o + 1], expected[o + 2], expected[o + 3]) = (frame[o], frame[o + 1], frame[o + 2], 255);
        }
        return expected;
    }

    private static void AssertDecodes(byte[] file, byte[][] frames)
    {
        GifTestImage image = GifTestReader.Read(file);
        Assert.Equal(frames.Length, image.Frames.Count);
        for (int k = 0; k < frames.Length; k++)
            Assert.Equal(Thresholded(frames[k]), image.Frames[k].BgraStraight);
    }

    private static readonly GifEncoderOptions Global = new() { Palette = GifPaletteMode.Global };

    // A red sprite moving over a two-colour checker.
    private static byte[][] Sprite() =>
        [
            .. Enumerable
                .Range(0, 3)
                .Select(k =>
                    Frame(
                        24,
                        16,
                        (x, y) =>
                            x >= 2 + (4 * k) && x < 8 + (4 * k) && y is >= 4 and < 10 ? (0, 0, 255, 255)
                            : (x + y) % 2 == 0 ? (200, 200, 200, 255)
                            : (40, 40, 40, 255)
                    )
                ),
        ];

    // The clearing animation of GifFrameOptimisationTests: frame 1 is opaque where frame 2 is transparent.
    private static byte[][] Clearing() =>
        [
            Frame(16, 16, (x, y) => x is >= 4 and < 6 && y is >= 4 and < 6 ? (10, 20, 30, 255) : Clear),
            Frame(16, 16, (x, y) => x is >= 4 and < 10 && y is >= 4 and < 10 ? (90, 80, 70, 255) : Clear),
            Frame(16, 16, (x, y) => x is >= 10 and < 14 && y is >= 10 and < 14 ? (1, 2, 3, 255) : Clear),
            Frame(16, 16, (x, y) => x is >= 10 and < 14 && y is >= 10 and < 14 ? (1, 2, 3, 255) : Clear),
        ];

    [Fact]
    public void Palette_modes_place_their_tables()
    {
        byte[][] frames = Sprite();

        byte[] global = Encode(24, 16, frames, Global);
        byte[] local = Encode(24, 16, frames, new GifEncoderOptions { Palette = GifPaletteMode.Local });

        GifListing g = GifTestReader.List(global);
        Assert.NotNull(g.GlobalTable);
        Assert.Equal(0, g.BackgroundIndex);
        Assert.Equal(3, g.Frames.Count);
        Assert.All(g.Frames, f => Assert.Null(f.LocalTable));
        GifListing l = GifTestReader.List(local);
        Assert.Null(l.GlobalTable);
        Assert.Equal(3, l.Frames.Count);
        Assert.All(l.Frames, f => Assert.NotNull(f.LocalTable));
        AssertDecodes(global, frames);
        AssertDecodes(local, frames);
    }

    [Fact]
    public void Global_pulls_every_frame_first()
    {
        static List<long> PullLengths(GifPaletteMode mode)
        {
            byte[][] frames = Sprite();
            using var output = new MemoryStream();
            var lengths = new List<long>();
            IEnumerable<EncodeFrame> Frames()
            {
                foreach (byte[] f in frames)
                {
                    lengths.Add(output.Length);
                    yield return new EncodeFrame(PixelBuffer.Wrap(f, 24, 16, PixelFormat.Bgra8, 96), TimeSpan.Zero);
                }
                lengths.Add(output.Length);
            }
            new GifCodec().Encode(Frames(), output, new GifEncoderOptions { Palette = mode }, CancellationToken.None);
            Assert.NotEqual(0, output.Length);
            return lengths;
        }

        Assert.Equal([0, 0, 0, 0], PullLengths(GifPaletteMode.Global));
        Assert.Contains(PullLengths(GifPaletteMode.Local), length => length > 0);
    }

    public static TheoryData<PaletteQuantizer, PaletteDither, GifPaletteMode> Options()
    {
        var data = new TheoryData<PaletteQuantizer, PaletteDither, GifPaletteMode>();
        foreach (PaletteQuantizer q in Enum.GetValues<PaletteQuantizer>())
        {
            foreach (PaletteDither d in Enum.GetValues<PaletteDither>())
            {
                foreach (GifPaletteMode m in Enum.GetValues<GifPaletteMode>())
                    data.Add(q, d, m);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Options))]
    public void Exact_path_round_trips_in_both_modes(PaletteQuantizer quantizer, PaletteDither dither, GifPaletteMode mode)
    {
        // 24 colours over the three frames with partial alpha on both sides of 128, a clearing frame 1 and a
        // transparent area in frame 0: 25 entries with the transparent one.
        static (int, int, int, int) Colour(int c, int alpha) => (c * 11, 250 - (c * 9), (c * 37) % 256, alpha);
        byte[][] frames =
        [
            Frame(12, 10, (x, y) => y < 2 ? (5, 5, 5, x * 20) : Colour(((y * 12) + x) % 10, 255)),
            Frame(12, 10, (x, y) => y < 6 ? Colour(10 + ((x + y) % 8), 130) : Colour(((y * 12) + x) % 10, 255)),
            Frame(12, 10, (x, y) => y >= 6 ? Colour(18 + (x % 5), 255) : Clear),
        ];
        var options = new GifEncoderOptions
        {
            Quantizer = quantizer,
            Dither = dither,
            MaxColors = 25,
            Palette = mode,
        };

        byte[] file = Encode(12, 10, frames, options);

        AssertDecodes(file, frames);
        GifListing listing = GifTestReader.List(file);
        Assert.Equal(mode == GifPaletteMode.Global, listing.GlobalTable is not null);
    }

    [Theory]
    [InlineData("size")]
    [InlineData("format")]
    [InlineData("delay")]
    [InlineData("empty")]
    public void Global_writes_nothing_on_a_frame_error(string error)
    {
        byte[][] frames = Sprite();
        IEnumerable<EncodeFrame> Frames()
        {
            if (error == "empty")
                yield break;
            for (int k = 0; k < 2; k++)
                yield return new EncodeFrame(PixelBuffer.Wrap(frames[k], 24, 16, PixelFormat.Bgra8, 96), TimeSpan.Zero);
            yield return error switch
            {
                "size" => new EncodeFrame(PixelBuffer.Wrap(new byte[23 * 16 * 4], 23, 16, PixelFormat.Bgra8, 92), TimeSpan.Zero),
                "format" => new EncodeFrame(PixelBuffer.Wrap(new byte[24 * 16 * 3], 24, 16, PixelFormat.Rgb8, 72), TimeSpan.Zero),
                _ => new EncodeFrame(PixelBuffer.Wrap(frames[2], 24, 16, PixelFormat.Bgra8, 96), TimeSpan.FromSeconds(-1)),
            };
        }

        using var output = new MemoryStream();
        Assert.Throws<ArgumentException>(() => new GifCodec().Encode(Frames(), output, Global, CancellationToken.None));

        Assert.Equal(0, output.Length);
        if (error == "empty")
        {
            using var local = new MemoryStream();
            Assert.Throws<ArgumentException>(() =>
                new GifCodec().Encode(Frames(), local, new GifEncoderOptions(), CancellationToken.None)
            );
            Assert.Equal(0, local.Length);
        }
    }

    [Fact]
    public void Global_copies_the_callers_buffer()
    {
        var bytes = new byte[8 * 8 * 4];
        var buffer = PixelBuffer.Wrap(bytes, 8, 8, PixelFormat.Bgra8, 32);
        byte[][] expected = [.. Enumerable.Range(0, 3).Select(k => Frame(8, 8, (x, y) => x <= k * 3 ? (9, 9, 9, 255) : Clear))];
        IEnumerable<EncodeFrame> Frames()
        {
            for (int k = 0; k < 3; k++)
            {
                expected[k].CopyTo(bytes, 0);
                yield return new EncodeFrame(buffer, TimeSpan.Zero);
            }
            Array.Clear(bytes);
        }

        using var output = new MemoryStream();
        new GifCodec().Encode(Frames(), output, Global, CancellationToken.None);

        Assert.NotNull(GifTestReader.List(output.ToArray()).GlobalTable);
        AssertDecodes(output.ToArray(), expected);
    }

    [Fact]
    public void Global_clearing_frames_carry_transparency()
    {
        byte[][] frames = Clearing();

        byte[] file = Encode(16, 16, frames, Global);

        GifListing listing = GifTestReader.List(file);
        Assert.NotNull(listing.GlobalTable);
        GifListedFrame clearing = listing.Frames[1];
        Assert.Equal(2, clearing.Disposal);
        Assert.True(clearing.TransparentIndex >= 0);
        Assert.Null(clearing.LocalTable);
        AssertDecodes(file, frames);
    }

    [Theory]
    [InlineData(PaletteQuantizer.MedianCut)]
    [InlineData(PaletteQuantizer.Wu)]
    public void Global_reduces_every_frame_to_one_table(PaletteQuantizer quantizer)
    {
        // 400 colours per frame, different in each, reduced to 15 entries plus frame 0's transparent one.
        byte[][] frames =
        [
            .. Enumerable
                .Range(0, 2)
                .Select(k => Frame(20, 20, (x, y) => k == 0 && x == 0 && y == 0 ? Clear : (x * 12, y * 12, k * 120, 255))),
        ];

        byte[] file = Encode(
            20,
            20,
            frames,
            new GifEncoderOptions
            {
                Quantizer = quantizer,
                MaxColors = 16,
                Palette = GifPaletteMode.Global,
            }
        );

        GifListing listing = GifTestReader.List(file);
        Assert.Equal(16 * 3, listing.GlobalTable!.Length);
        Assert.All(listing.Frames, f => Assert.Null(f.LocalTable));
        GifTestImage image = GifTestReader.Read(file);
        var entries = new HashSet<(byte, byte, byte)>();
        for (int e = 0; e < 16; e++)
            entries.Add((listing.GlobalTable[(e * 3) + 2], listing.GlobalTable[(e * 3) + 1], listing.GlobalTable[e * 3]));
        foreach (GifTestFrame frame in image.Frames)
        {
            for (int o = 0; o < frame.BgraStraight.Length; o += 4)
            {
                if (frame.BgraStraight[o + 3] != 0)
                    Assert.Contains((frame.BgraStraight[o], frame.BgraStraight[o + 1], frame.BgraStraight[o + 2]), entries);
            }
        }
        Assert.Equal(0, image.Frames[0].BgraStraight[3]);
    }

    [Fact]
    public void Global_exactly_max_colours_draws_instead_of_skipping()
    {
        // Two opaque frames of 16 colours together: skipping pixel (3, 0), unchanged inside frame 1's region, would need
        // a 17th entry.
        static (int, int, int, int) Colour(int c) => (c * 16, 255 - (c * 16), c * 7, 255);
        byte[] first = Frame(8, 8, (x, y) => Colour(((y * 8) + x) % 12));
        byte[] second = Frame(8, 8, (x, y) => y < 2 && (x, y) != (3, 0) ? Colour(12 + (x % 4)) : Colour(((y * 8) + x) % 12));

        byte[] file = Encode(8, 8, [first, second], new GifEncoderOptions { MaxColors = 16, Palette = GifPaletteMode.Global });

        GifListing listing = GifTestReader.List(file);
        Assert.Equal(16 * 3, listing.GlobalTable!.Length);
        Assert.All(listing.Frames, f => Assert.Equal(-1, f.TransparentIndex));
        AssertDecodes(file, [first, second]);
    }
}
