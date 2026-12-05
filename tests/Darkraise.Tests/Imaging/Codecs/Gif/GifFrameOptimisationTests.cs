using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifFrameOptimisationTests
{
    private delegate (int B, int G, int R, int A) Pixel(int x, int y);

    private static byte[] Frame(int w, int h, Pixel pixel)
    {
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var (b, g, r, a) = pixel(x, y);
                bytes.AsSpan(((y * w) + x) * 4, 4).SetTo((byte)b, (byte)g, (byte)r, (byte)a);
            }
        }
        return bytes;
    }

    private static readonly (int, int, int, int) Clear = (0, 0, 0, 0);

    private static byte[] Encode(int w, int h, byte[][] frames, GifEncoderOptions? options = null)
    {
        using var output = new MemoryStream();
        new GifCodec().Encode(
            frames.Select(f => new EncodeFrame(
                PixelBuffer.Wrap(f, w, h, PixelFormat.Bgra8, w * 4),
                TimeSpan.FromMilliseconds(50)
            )),
            output,
            options ?? new GifEncoderOptions(),
            CancellationToken.None
        );
        return output.ToArray();
    }

    // Alpha below 128 reads back as (0, 0, 0, 0), anything else as opaque.
    private static byte[] Thresholded(byte[] frame)
    {
        var expected = new byte[frame.Length];
        for (int o = 0; o < frame.Length; o += 4)
        {
            if (frame[o + 3] >= 128)
                expected.AsSpan(o, 4).SetTo(frame[o], frame[o + 1], frame[o + 2], 255);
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

    private static (int, int, int, int) Region(GifListedFrame f) => (f.X, f.Y, f.Width, f.Height);

    [Fact]
    public void Moving_sprite_writes_changed_regions()
    {
        byte[][] frames =
        [
            .. Enumerable
                .Range(0, 3)
                .Select(k =>
                    Frame(
                        64,
                        48,
                        (x, y) =>
                            x >= 5 + (5 * k) && x < 15 + (5 * k) && y >= 10 && y < 20 ? (0, 0, 255, 255)
                            : (x + y) % 2 == 0 ? (200, 200, 200, 255)
                            : (40, 40, 40, 255)
                    )
                ),
        ];

        byte[] file = Encode(64, 48, frames);

        GifListing listing = GifTestReader.List(file);
        Assert.Equal((0, 0, 64, 48), Region(listing.Frames[0]));
        Assert.Equal((5, 10, 15, 10), Region(listing.Frames[1]));
        Assert.Equal((10, 10, 15, 10), Region(listing.Frames[2]));
        foreach (GifListedFrame f in listing.Frames.Skip(1))
        {
            Assert.Equal(1, f.Disposal);
            // Column 5 of the region is under the sprite in both frames: unchanged, so transparent.
            Assert.Equal(f.TransparentIndex, f.Indices[5]);
        }
        AssertDecodes(file, frames);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Clearing_frame_uses_disposal_2(bool partlyTransparent)
    {
        byte[][] frames =
        [
            Frame(16, 16, (x, y) => x is >= 4 and < 6 && y is >= 4 and < 6 ? (10, 20, 30, 255) : Clear),
            Frame(16, 16, (x, y) => !partlyTransparent || (x is >= 4 and < 10 && y is >= 4 and < 10) ? (90, 80, 70, 255) : Clear),
            Frame(16, 16, (x, y) => x is >= 10 and < 14 && y is >= 10 and < 14 ? (1, 2, 3, 255) : Clear),
            Frame(16, 16, (x, y) => x is >= 10 and < 14 && y is >= 10 and < 14 ? (1, 2, 3, 255) : Clear),
        ];

        byte[] file = Encode(16, 16, frames);

        GifListing listing = GifTestReader.List(file);
        GifListedFrame clearing = listing.Frames[1];
        Assert.Equal(partlyTransparent ? (4, 4, 6, 6) : (0, 0, 16, 16), Region(clearing));
        Assert.Equal(2, clearing.Disposal);
        Assert.True(clearing.TransparentIndex >= 0);
        Assert.Equal((10, 10, 4, 4), Region(listing.Frames[2]));
        Assert.Equal(1, listing.Frames[2].Disposal);
        AssertDecodes(file, frames);
    }

    [Fact]
    public void Sprite_on_transparent_canvas_stays_small()
    {
        byte[][] frames =
        [
            .. Enumerable
                .Range(0, 4)
                .Select(k =>
                    Frame(32, 32, (x, y) => x >= 4 * k && x < (4 * k) + 4 && y is >= 8 and < 12 ? (0, 255, 0, 255) : Clear)
                ),
        ];

        byte[] file = Encode(32, 32, frames);

        GifListing listing = GifTestReader.List(file);
        Assert.True(listing.Frames[1].Width * listing.Frames[1].Height < 32 * 32);
        Assert.True(listing.Frames[2].Width * listing.Frames[2].Height < 32 * 32);
        Assert.Equal((0, 0, 32, 32), Region(listing.Frames[3]));
        Assert.Equal(2, listing.Frames[3].Disposal);
        AssertDecodes(file, frames);
    }

    [Fact]
    public void Exactly_max_colours_draws_instead_of_skipping()
    {
        (byte, byte, byte, byte) Colour(int c) => ((byte)(c * 16), (byte)(255 - (c * 16)), (byte)(c * 7), 255);
        byte[] first = Frame(8, 8, (x, y) => Colour(((y * 8) + x) % 16));
        // The first three rows move one colour along, except pixel 20, so the 23 changed pixels hold all 16 colours.
        byte[] second = Frame(
            8,
            8,
            (x, y) =>
            {
                int i = (y * 8) + x;
                return i < 24 && i != 20 ? Colour((i + 1) % 16) : Colour(i % 16);
            }
        );

        byte[] file = Encode(8, 8, [first, second], new GifEncoderOptions { MaxColors = 16 });

        GifListedFrame later = GifTestReader.List(file).Frames[1];
        Assert.Equal((0, 0, 8, 3), Region(later));
        Assert.Equal(-1, later.TransparentIndex);
        AssertDecodes(file, [first, second]);
    }

    // Frame 0 holds a transparent pixel, so the last frame would restart the loop with disposal 2 over the whole screen;
    // that plan needs a transparent entry beside frame 1's 16 colours, 17 in all, so the exact plain frame stays.
    [Fact]
    public void Loop_restart_is_dropped_when_its_transparent_entry_costs_the_exact_path()
    {
        (int, int, int, int) First(int c) => ((byte)(c * 16), (byte)(255 - (c * 16)), (byte)(c * 7), 255);
        (int, int, int, int) Second(int c) => ((byte)(c * 16 + 8), (byte)(c * 5), (byte)(255 - (c * 9)), 255);
        byte[] first = Frame(8, 8, (x, y) => x == 0 && y == 0 ? Clear : First(((y * 8) + x) % 15));
        byte[] second = Frame(8, 8, (x, y) => Second(((y * 8) + x) % 16));

        byte[] file = Encode(8, 8, [first, second], new GifEncoderOptions { MaxColors = 16 });

        GifListedFrame last = GifTestReader.List(file).Frames[1];
        Assert.Equal((0, 0, 8, 8), Region(last));
        Assert.Equal(1, last.Disposal);
        Assert.Equal(-1, last.TransparentIndex);
        AssertDecodes(file, [first, second]);
    }

    [Fact]
    public void Local_mode_copies_the_callers_buffer()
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
        }

        using var output = new MemoryStream();
        new GifCodec().Encode(Frames(), output, new GifEncoderOptions(), CancellationToken.None);

        AssertDecodes(output.ToArray(), expected);
    }

    [Fact]
    public void Rgba8_equals_its_Bgra8_twin()
    {
        byte[][] bgra =
        [
            .. Enumerable
                .Range(0, 3)
                .Select(k => Frame(9, 7, (x, y) => ((byte)(x * 20), (byte)(y * 30), (byte)(k * 80), (byte)(x == k ? 0 : 255)))),
        ];
        byte[][] rgba = [.. bgra.Select(f => f.Chunk(4).SelectMany(p => new[] { p[2], p[1], p[0], p[3] }).ToArray())];
        using var fromBgra = new MemoryStream();
        using var fromRgba = new MemoryStream();
        var codec = new GifCodec();

        codec.Encode(
            bgra.Select(f => new EncodeFrame(PixelBuffer.Wrap(f, 9, 7, PixelFormat.Bgra8, 36), TimeSpan.Zero)),
            fromBgra,
            new GifEncoderOptions(),
            default
        );
        codec.Encode(
            rgba.Select(f => new EncodeFrame(PixelBuffer.Wrap(f, 9, 7, PixelFormat.Rgba8, 36), TimeSpan.Zero)),
            fromRgba,
            new GifEncoderOptions(),
            default
        );

        Assert.Contains(PixelFormat.Rgba8, codec.EncodeFormats);
        Assert.Equal(fromBgra.ToArray(), fromRgba.ToArray());
    }

    [Fact]
    public void Bad_frame_3_writes_none_of_it()
    {
        IEnumerable<EncodeFrame> Frames()
        {
            for (int k = 0; k < 3; k++)
                yield return new EncodeFrame(
                    PixelBuffer.Wrap(
                        Frame(6, 6, (x, y) => x == k ? (1, 1, 1, 255) : (200, 0, 0, 255)),
                        6,
                        6,
                        PixelFormat.Bgra8,
                        24
                    ),
                    TimeSpan.Zero
                );
            yield return new EncodeFrame(PixelBuffer.Wrap(new byte[5 * 6 * 4], 5, 6, PixelFormat.Bgra8, 20), TimeSpan.Zero);
        }

        using var output = new MemoryStream();
        Assert.Throws<ArgumentException>(() => new GifCodec().Encode(Frames(), output, new GifEncoderOptions(), default));

        Assert.Equal(2, GifTestReader.List(output.ToArray()).Frames.Count);
    }
}

file static class SpanExtensions
{
    public static void SetTo(this Span<byte> pixel, byte b, byte g, byte r, byte a)
    {
        pixel[0] = b;
        pixel[1] = g;
        pixel[2] = r;
        pixel[3] = a;
    }
}
