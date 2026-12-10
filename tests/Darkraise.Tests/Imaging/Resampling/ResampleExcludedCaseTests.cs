using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Resampling;

// The cases conformance/resample excludes because its reference follows another convention than the design's
// formulas, each class held here by values worked out by hand from those formulas. ResampleManifestGuardTests reads
// the "excluded:" comments: every excluded id stands above the fact that covers its class.
public sealed class ResampleExcludedCaseTests
{
    private static readonly PixelFormat GrayFloat = new(ColorModel.Gray, SampleType.Float32, AlphaMode.None);
    private static readonly PixelFormat RgbaFloat = new(ColorModel.Rgb, SampleType.Float32, AlphaMode.Straight, ChannelOrder.Rgb);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // 37 to 10 is 3.7:1. Output i is centred on 3.7·(i + 0.5) − 0.5 and the stretched box reaches 1.85 to each side,
    // so it is the plain mean of the source pixels strictly inside: 0-3, 4-6, 7-10, 11-14, 15-18, 19-21, 22-25,
    // 26-29, 30-32, 33-36. The reference weights the pixels at a window's ends by their covered part instead.
    // excluded: box-down-3p7x-gray8
    // excluded: box-down-3p7x-gray8-linear
    // excluded: box-down-3p7x-rgb16
    // excluded: box-down-3p7x-rgb16-linear
    // excluded: box-down-3p7x-rgb8
    // excluded: box-down-3p7x-rgb8-linear
    // excluded: box-down-3p7x-rgba8
    // excluded: box-down-3p7x-rgba8-linear
    // excluded: box-down-3p7x-rgba8p
    // excluded: box-down-3p7x-rgba8p-linear
    // excluded: box-down-3p7x-rgbaf32
    // excluded: box-down-3p7x-rgbaf32-linear
    [Fact]
    public void Box_at_3_7_to_1_is_the_mean_of_the_pixels_inside_its_window()
    {
        float[] means = [1.5f, 5f, 8.5f, 12.5f, 16.5f, 20f, 23.5f, 27.5f, 31f, 34.5f];
        AssertSeparable(new SizeI(37, 37), new SizeI(10, 10), means, means);
    }

    // 4 to 10 enlarges by 2.5, so the box keeps its half-pixel reach and output i is centred on 0.4·(i + 0.5) − 0.5:
    // −0.3, 0.1, 0.5, 0.9, 1.3, 1.7, 2.1, 2.5, 2.9, 3.3. A centre takes the one pixel within half a pixel of it; the
    // centres 0.5 and 2.5 lie exactly half a pixel from two, which count one half each. The reference blends across
    // every pixel border.
    // excluded: box-up-2p5x-gray8
    // excluded: box-up-2p5x-gray8-linear
    // excluded: box-up-2p5x-rgb16
    // excluded: box-up-2p5x-rgb16-linear
    // excluded: box-up-2p5x-rgb8
    // excluded: box-up-2p5x-rgb8-linear
    // excluded: box-up-2p5x-rgba8
    // excluded: box-up-2p5x-rgba8-linear
    // excluded: box-up-2p5x-rgba8p
    // excluded: box-up-2p5x-rgba8p-linear
    // excluded: box-up-2p5x-rgbaf32
    // excluded: box-up-2p5x-rgbaf32-linear
    [Fact]
    public void Box_enlarging_by_2_5_takes_one_pixel_or_two_at_a_tie()
    {
        float[] taken = [0f, 0f, 0.5f, 1f, 1f, 2f, 2f, 2.5f, 3f, 3f];
        AssertSeparable(new SizeI(4, 4), new SizeI(10, 10), taken, taken);
    }

    // The width is reduced 5 to 3 (centres 1/3, 2 and 3 2/3, reach 5/6: pixels 0-1, 2, 3-4) while the height is
    // enlarged 3 to 4 (centres −0.125, 0.625, 1.375, 2.125, reach 0.5: rows 0, 1, 1, 2).
    // excluded: box-aniso-2x-1p5x-gray8
    // excluded: box-aniso-2x-1p5x-gray8-linear
    // excluded: box-aniso-2x-1p5x-rgb16
    // excluded: box-aniso-2x-1p5x-rgb16-linear
    // excluded: box-aniso-2x-1p5x-rgb8
    // excluded: box-aniso-2x-1p5x-rgb8-linear
    // excluded: box-aniso-2x-1p5x-rgba8
    // excluded: box-aniso-2x-1p5x-rgba8-linear
    // excluded: box-aniso-2x-1p5x-rgba8p
    // excluded: box-aniso-2x-1p5x-rgba8p-linear
    // excluded: box-aniso-2x-1p5x-rgbaf32
    // excluded: box-aniso-2x-1p5x-rgbaf32-linear
    [Fact]
    public void Box_reducing_one_axis_and_enlarging_the_other_follows_each_axis_s_rule()
    {
        AssertSeparable(new SizeI(5, 3), new SizeI(3, 4), [0.5f, 2f, 3.5f], [0f, 1f, 1f, 2f]);
    }

    // A row of two opaque pixels and two transparent ones, enlarged 4 to 8 with the Keys cubic. Output 5 is centred
    // on 2.25 and reads pixels 1, 2, 3 with the weights −0.0703125, 0.8671875 and 0.203125 (the tap past the edge
    // folded onto pixel 3); output 6 reads them with −0.0234375, 0.2265625 and 0.796875. Only pixel 1 has alpha, so
    // the filtered alpha is the negative weight and the premultiplied colour over it is pixel 1's colour. The
    // reference returns the filtered straight colour where the alpha is not positive. Mitchell and Lanczos3 have
    // negative lobes too: wherever their filtered alpha is negative the colour is the opaque pixels' own.
    // excluded: bicubic-aniso-2x-1p5x-rgbaf32
    // excluded: bicubic-aniso-2x-1p5x-rgbaf32-linear
    // excluded: lanczos3-aniso-2x-1p5x-rgbaf32
    // excluded: lanczos3-aniso-2x-1p5x-rgbaf32-linear
    // excluded: mitchell-aniso-2x-1p5x-rgbaf32
    // excluded: mitchell-aniso-2x-1p5x-rgbaf32-linear
    [Fact]
    public void A_negative_filtered_alpha_still_divides_the_colour()
    {
        float[] opaque = [0.25f, 0.5f, 0.75f, 1f];
        float[] transparent = [0.6f, 0.9f, 0.3f, 0f];
        using (PixelBuffer row = Row(RgbaFloat, [0.9f, 0.1f, 0.2f, 1f], opaque, transparent, transparent))
        using (PixelBuffer wide = Resize(row, new SizeI(8, 1), ResampleFilter.Bicubic))
        {
            ReadOnlySpan<float> pixels = MemoryMarshal.Cast<byte, float>(wide.GetRow(0, 0))[..32];
            AssertPixel([0.25f, 0.5f, 0.75f, -0.0703125f], pixels.Slice(5 * 4, 4));
            AssertPixel([0.25f, 0.5f, 0.75f, -0.0234375f], pixels.Slice(6 * 4, 4));
        }

        foreach (ResampleFilter filter in (ResampleFilter[])[ResampleFilter.Mitchell, ResampleFilter.Lanczos3])
        {
            using PixelBuffer row = Row(RgbaFloat, opaque, opaque, opaque, transparent, transparent, transparent);
            using PixelBuffer wide = Resize(row, new SizeI(12, 1), filter);
            ReadOnlySpan<float> pixels = MemoryMarshal.Cast<byte, float>(wide.GetRow(0, 0))[..48];
            int negative = 0;
            for (int x = 0; x < 12; x++)
            {
                if (pixels[x * 4 + 3] >= 0f)
                    continue;
                negative++;
                AssertPixel([0.25f, 0.5f, 0.75f, pixels[x * 4 + 3]], pixels.Slice(x * 4, 4));
            }
            Assert.True(negative > 0, $"{filter}: no filtered alpha was negative");
        }
    }

    // A source whose pixel (x, y) holds x + 100·y: a box result is then across[i] + 100·down[k], the two axes' own
    // means.
    private static void AssertSeparable(SizeI source, SizeI target, float[] across, float[] down)
    {
        using PixelBuffer image = PixelBuffer.Allocate(source.Width, source.Height, GrayFloat);
        for (int y = 0; y < source.Height; y++)
        {
            Span<float> row = MemoryMarshal.Cast<byte, float>(image.GetRow(0, y));
            for (int x = 0; x < source.Width; x++)
                row[x] = x + 100f * y;
        }

        using PixelBuffer resized = Resize(image, target, ResampleFilter.Box);
        for (int k = 0; k < target.Height; k++)
        {
            ReadOnlySpan<float> row = MemoryMarshal.Cast<byte, float>(resized.GetRow(0, k));
            for (int i = 0; i < target.Width; i++)
                Assert.True(
                    MathF.Abs(row[i] - (across[i] + 100f * down[k])) <= 0.01f,
                    $"({i}, {k}) is {row[i]:R}, not {across[i] + 100f * down[k]:R}"
                );
        }
    }

    private static PixelBuffer Resize(PixelBuffer source, SizeI size, ResampleFilter filter) =>
        Resampler.Resize(source, size, new ResampleOptions { Filter = filter }, Ct);

    private static PixelBuffer Row(PixelFormat format, params float[][] pixels)
    {
        PixelBuffer row = PixelBuffer.Allocate(pixels.Length, 1, format);
        Span<float> samples = MemoryMarshal.Cast<byte, float>(row.GetRow(0, 0));
        for (int x = 0; x < pixels.Length; x++)
            pixels[x].CopyTo(samples[(x * pixels[x].Length)..]);
        return row;
    }

    private static void AssertPixel(ReadOnlySpan<float> expected, ReadOnlySpan<float> actual)
    {
        for (int c = 0; c < expected.Length; c++)
            Assert.True(MathF.Abs(actual[c] - expected[c]) <= 1e-6f, $"channel {c} is {actual[c]:R}, not {expected[c]:R}");
    }
}
