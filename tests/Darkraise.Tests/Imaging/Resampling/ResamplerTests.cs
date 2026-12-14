using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Resampling;

public sealed class ResamplerTests
{
    internal static readonly ResampleFilter[] AllFilters = Enum.GetValues<ResampleFilter>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Equal_size_copies_and_constants_stay()
    {
        using PixelBuffer noise = Noise(37, 29, PixelFormat.Rgba8, seed: 7);
        foreach (ResampleFilter filter in AllFilters)
        {
            using PixelBuffer same = Resampler.Resize(noise, new SizeI(37, 29), new ResampleOptions { Filter = filter }, Ct);
            Assert.Equal(Bytes(noise), Bytes(same));
        }

        (SizeI From, SizeI To)[] scales =
        [
            (new SizeI(37, 29), new SizeI(10, 8)),
            (new SizeI(10, 8), new SizeI(37, 29)),
            (new SizeI(37, 29), new SizeI(37, 8)),
        ];
        foreach (PixelFormat format in AcceptedFormats())
        {
            byte[] pixel = ConstantPixel(format);
            foreach ((SizeI from, SizeI to) in scales)
            {
                using PixelBuffer source = Constant(from, format, pixel);
                foreach (ResampleFilter filter in AllFilters)
                {
                    using PixelBuffer result = Resampler.Resize(source, to, new ResampleOptions { Filter = filter }, Ct);
                    Assert.Equal(to, new SizeI(result.Width, result.Height));
                    Assert.Equal(format, result.Format);
                    AssertConstant(result, pixel, $"{format} {filter} {from} to {to}");
                }
            }
        }
    }

    [Fact]
    public void Transparent_red_does_not_bleed()
    {
        using PixelBuffer source = PixelBuffer.Allocate(8, 1, PixelFormat.Rgba8);
        Span<byte> row = source.GetRow(0, 0);
        for (int x = 0; x < 8; x++)
        {
            ReadOnlySpan<byte> pixel = x < 4 ? [255, 0, 0, 0] : [0, 0, 255, 255];
            pixel.CopyTo(row[(x * 4)..]);
        }

        using PixelBuffer halved = Resampler.Resize(
            source,
            new SizeI(4, 1),
            new ResampleOptions { Filter = ResampleFilter.Bilinear },
            Ct
        );

        byte[] pixels = halved.GetRow(0, 0)[..16].ToArray();
        for (int x = 0; x < 4; x++)
        {
            Assert.Equal(0, pixels[x * 4]);
        }

        Assert.Equal(new byte[] { 0, 0, 0, 0 }, pixels[..4]);
        // The second pixel takes one eighth of its weight from the first blue pixel and nothing else that is visible.
        Assert.Equal(new byte[] { 0, 0, 255, 32 }, pixels[4..8]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, pixels[12..16]);
    }

    [Fact]
    public void Checkerboard_box()
    {
        using PixelBuffer board = PixelBuffer.Allocate(8, 8, PixelFormat.Gray8);
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            board.GetRow(0, y)[x] = (byte)(((x + y) & 1) == 0 ? 0 : 255);

        using PixelBuffer plain = Resampler.Resize(
            board,
            new SizeI(4, 4),
            new ResampleOptions { Filter = ResampleFilter.Box },
            Ct
        );
        using PixelBuffer linear = Resampler.Resize(
            board,
            new SizeI(4, 4),
            new ResampleOptions { Filter = ResampleFilter.Box, LinearLight = true },
            Ct
        );

        Assert.All(Bytes(plain), value => Assert.Equal(128, value));
        Assert.All(Bytes(linear), value => Assert.Equal(188, value));
    }

    [Fact]
    public void Refusals()
    {
        using PixelBuffer planar = PixelBuffer.Allocate(8, 8, PixelFormat.YCbCr420Planar8);
        var refused = Assert.Throws<NotSupportedException>(() => Resampler.Resize(planar, new SizeI(4, 4), null, Ct));
        Assert.Contains(PixelFormat.YCbCr420Planar8.ToString(), refused.Message, StringComparison.Ordinal);
        Assert.False(Resampler.Supports(PixelFormat.YCbCr420Planar8));
        Assert.False(Resampler.Supports(new PixelFormat(ColorModel.YCbCr, SampleType.UInt8)));
        Assert.True(Resampler.Supports(PixelFormat.Rgba8));

        var linear = new ResampleOptions { LinearLight = true };
        using PixelBuffer cmyk = PixelBuffer.Allocate(8, 8, PixelFormat.Cmyk8);
        using PixelBuffer lab = PixelBuffer.Allocate(8, 8, new PixelFormat(ColorModel.Lab, SampleType.UInt16));
        Assert.Throws<ArgumentException>(() => Resampler.Resize(cmyk, new SizeI(4, 4), linear, Ct));
        Assert.Throws<ArgumentException>(() => Resampler.Resize(lab, new SizeI(4, 4), linear, Ct));
        using PixelBuffer plainCmyk = Resampler.Resize(cmyk, new SizeI(4, 4), null, Ct);
        Assert.Equal(PixelFormat.Cmyk8, plainCmyk.Format);

        using PixelBuffer noise = Noise(8, 8, PixelFormat.Rgba8, seed: 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => Resampler.Resize(noise, new SizeI(0, 5), null, Ct));
        Assert.Throws<ArgumentOutOfRangeException>(() => Resampler.Resize(noise, new SizeI(5, -1), null, Ct));
        Assert.Throws<ArgumentException>(() =>
            Resampler.Resize(noise, new SizeI(4, 4), new ResampleOptions { SourceRegion = new RectI(6, 6, 4, 4) }, Ct)
        );

        using PixelBuffer cropped = Resampler.Resize(
            noise,
            new SizeI(4, 4),
            new ResampleOptions { SourceRegion = new RectI(2, 2, 4, 4) },
            Ct
        );
        using PixelBuffer crop = Crop(noise, new RectI(2, 2, 4, 4));
        Assert.Equal(Bytes(crop), Bytes(cropped));
    }

    [Fact]
    public void Bilinear_matches_hand_computed_values_on_both_axes()
    {
        // Halving four samples weighs them 0.5, 0.375, 0.125 from the near edge: 69 and 211.
        byte[] samples = [16, 96, 200, 248];
        using PixelBuffer row = PixelBuffer.Allocate(4, 1, PixelFormat.Gray8);
        samples.CopyTo(row.GetRow(0, 0));
        using PixelBuffer column = PixelBuffer.Allocate(1, 4, PixelFormat.Gray8);
        for (int y = 0; y < 4; y++)
            column.GetRow(0, y)[0] = samples[y];
        var bilinear = new ResampleOptions { Filter = ResampleFilter.Bilinear };

        using PixelBuffer narrow = Resampler.Resize(row, new SizeI(2, 1), bilinear, Ct);
        using PixelBuffer shallow = Resampler.Resize(column, new SizeI(1, 2), bilinear, Ct);
        Assert.Equal(new byte[] { 69, 211 }, Bytes(narrow));
        Assert.Equal(new byte[] { 69, 211 }, Bytes(shallow));

        // Doubling two samples gives the ends unchanged and quarter steps between: 40, 80, 160, 200.
        using PixelBuffer pair = PixelBuffer.Allocate(2, 1, PixelFormat.Gray8);
        pair.GetRow(0, 0)[0] = 40;
        pair.GetRow(0, 0)[1] = 200;
        using PixelBuffer stack = PixelBuffer.Allocate(1, 2, PixelFormat.Gray8);
        stack.GetRow(0, 0)[0] = 40;
        stack.GetRow(0, 1)[0] = 200;

        using PixelBuffer wide = Resampler.Resize(pair, new SizeI(4, 1), bilinear, Ct);
        using PixelBuffer tall = Resampler.Resize(stack, new SizeI(1, 4), bilinear, Ct);
        Assert.Equal(new byte[] { 40, 80, 160, 200 }, Bytes(wide));
        Assert.Equal(new byte[] { 40, 80, 160, 200 }, Bytes(tall));
    }

    [Fact]
    public void Nearest_takes_the_pixel_under_each_centre()
    {
        using PixelBuffer source = Noise(5, 4, PixelFormat.Rgba16, seed: 11);
        var nearest = new ResampleOptions { Filter = ResampleFilter.Nearest, LinearLight = true };

        foreach (SizeI size in new[] { new SizeI(2, 2), new SizeI(13, 9), new SizeI(5, 1), new SizeI(1, 7) })
        {
            using PixelBuffer result = Resampler.Resize(source, size, nearest, Ct);
            for (int y = 0; y < size.Height; y++)
            for (int x = 0; x < size.Width; x++)
            {
                int sourceX = (int)Math.Floor((x + 0.5) * 5 / size.Width);
                int sourceY = (int)Math.Floor((y + 0.5) * 4 / size.Height);
                Assert.Equal(
                    source.GetRow(0, sourceY).Slice(sourceX * 8, 8).ToArray(),
                    result.GetRow(0, y).Slice(x * 8, 8).ToArray()
                );
            }
        }
    }

    [Theory]
    [InlineData(10, 8)]
    [InlineData(60, 45)]
    [InlineData(60, 8)]
    public void A_transposed_image_resizes_to_the_transposed_result(int width, int height)
    {
        using PixelBuffer source = Noise(37, 29, PixelFormat.Rgba8, seed: 5);
        using PixelBuffer turned = Transpose(source);
        foreach (ResampleFilter filter in AllFilters)
        {
            var options = new ResampleOptions { Filter = filter };
            using PixelBuffer result = Resampler.Resize(source, new SizeI(width, height), options, Ct);
            using PixelBuffer other = Resampler.Resize(turned, new SizeI(height, width), options, Ct);
            using PixelBuffer back = Transpose(other);

            // The two passes run in the other order, so a sample can land on the other side of a rounding tie.
            byte[] expected = Bytes(result);
            byte[] actual = Bytes(back);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.True(Math.Abs(expected[i] - actual[i]) <= 1, $"{filter}: byte {i} is {actual[i]}, not {expected[i]}");
            }
        }
    }

    [Fact]
    public void A_region_is_resized_like_its_crop()
    {
        using PixelBuffer source = Noise(12, 10, PixelFormat.Rgba8, seed: 9);
        var region = new RectI(3, 2, 7, 6);
        using PixelBuffer crop = Crop(source, region);
        foreach (ResampleFilter filter in AllFilters)
        {
            foreach (SizeI size in new[] { new SizeI(5, 4), new SizeI(15, 11) })
            {
                using PixelBuffer expected = Resampler.Resize(crop, size, new ResampleOptions { Filter = filter }, Ct);
                using PixelBuffer actual = Resampler.Resize(
                    source,
                    size,
                    new ResampleOptions { Filter = filter, SourceRegion = region },
                    Ct
                );
                Assert.Equal(Bytes(expected), Bytes(actual));
            }
        }
    }

    [Fact]
    public void Float_formats_keep_overshoot_and_integers_clamp()
    {
        // A step from 0 to 1 rings under Lanczos3: below 0 and above 1 in float, clamped to the range in 8 bits.
        using PixelBuffer step = PixelBuffer.Allocate(8, 1, new PixelFormat(ColorModel.Gray, SampleType.Float32));
        Span<float> samples = MemoryMarshal.Cast<byte, float>(step.GetRow(0, 0));
        for (int x = 0; x < 8; x++)
            samples[x] = x < 4 ? 0f : 1f;
        using PixelBuffer bytes = PixelBuffer.Allocate(8, 1, PixelFormat.Gray8);
        for (int x = 0; x < 8; x++)
            bytes.GetRow(0, 0)[x] = (byte)(x < 4 ? 0 : 255);

        using PixelBuffer floats = Resampler.Resize(step, new SizeI(16, 1), null, Ct);
        using PixelBuffer clamped = Resampler.Resize(bytes, new SizeI(16, 1), null, Ct);

        float[] values = MemoryMarshal.Cast<byte, float>(floats.GetRow(0, 0))[..16].ToArray();
        Assert.True(values.Min() < -0.01f, $"lowest {values.Min()}");
        Assert.True(values.Max() > 1.01f, $"highest {values.Max()}");
        byte[] levels = clamped.GetRow(0, 0)[..16].ToArray();
        Assert.Equal(0, levels.Min());
        Assert.Equal(255, levels.Max());
        for (int x = 0; x < 16; x++)
        {
            Assert.Equal(Math.Clamp(values[x], 0f, 1f) * 255f, levels[x], 0.51f);
        }
    }

    internal static IEnumerable<PixelFormat> AcceptedFormats(bool floats = false)
    {
        SampleType[] samples = floats ? [SampleType.Float16, SampleType.Float32] : [SampleType.UInt8, SampleType.UInt16];
        AlphaMode[] alphas = [AlphaMode.None, AlphaMode.Straight, AlphaMode.Premultiplied];
        foreach (SampleType sample in samples)
        foreach (AlphaMode alpha in alphas)
        {
            yield return new PixelFormat(ColorModel.Gray, sample, alpha);
            yield return new PixelFormat(ColorModel.Rgb, sample, alpha, ChannelOrder.Rgb);
            yield return new PixelFormat(ColorModel.Rgb, sample, alpha, ChannelOrder.Bgr);
            if (alpha != AlphaMode.None)
                yield return new PixelFormat(ColorModel.Rgb, sample, alpha, ChannelOrder.Rgb, alphaFirst: true);
            yield return new PixelFormat(ColorModel.Cmyk, sample, alpha);
            yield return new PixelFormat(ColorModel.Cmyk, sample, alpha, inverted: true);
            yield return new PixelFormat(ColorModel.Lab, sample, alpha);
        }
    }

    internal static PixelBuffer Noise(int width, int height, PixelFormat format, int seed)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(width, height, format);
        var random = new Random(seed);
        for (int y = 0; y < height; y++)
            random.NextBytes(buffer.GetRow(0, y)[..format.MinStride(0, width)]);
        return buffer;
    }

    internal static byte[] Bytes(PixelBuffer buffer)
    {
        int rowBytes = buffer.Format.MinStride(0, buffer.Width);
        byte[] bytes = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(bytes.AsSpan(y * rowBytes));
        return bytes;
    }

    internal static PixelBuffer Crop(PixelBuffer source, RectI region)
    {
        int pixelBytes = source.Format.BytesPerPixel(0);
        PixelBuffer crop = PixelBuffer.Allocate(region.Width, region.Height, source.Format);
        for (int y = 0; y < region.Height; y++)
        {
            source.GetRow(0, region.Y + y).Slice(region.X * pixelBytes, region.Width * pixelBytes).CopyTo(crop.GetRow(0, y));
        }

        return crop;
    }

    private static PixelBuffer Transpose(PixelBuffer source)
    {
        int pixelBytes = source.Format.BytesPerPixel(0);
        PixelBuffer turned = PixelBuffer.Allocate(source.Height, source.Width, source.Format);
        for (int y = 0; y < source.Height; y++)
        for (int x = 0; x < source.Width; x++)
            source.GetRow(0, y).Slice(x * pixelBytes, pixelBytes).CopyTo(turned.GetRow(0, x)[(y * pixelBytes)..]);
        return turned;
    }

    // One pixel with a different value in every channel; the alpha of a straight format is neither 0 nor the maximum.
    private static byte[] ConstantPixel(PixelFormat format)
    {
        int sampleBytes = format.BytesPerPixel(0) / format.ChannelCount;
        byte[] pixel = new byte[format.BytesPerPixel(0)];
        for (int channel = 0; channel < format.ChannelCount; channel++)
        {
            double unit = 0.15 + (0.17 * channel);
            Span<byte> sample = pixel.AsSpan(channel * sampleBytes, sampleBytes);
            switch (format.SampleType)
            {
                case SampleType.UInt8:
                    sample[0] = (byte)Math.Round(unit * 255);
                    break;
                case SampleType.UInt16:
                    MemoryMarshal.Write(sample, (ushort)Math.Round(unit * 65535));
                    break;
                case SampleType.Float16:
                    MemoryMarshal.Write(sample, (Half)unit);
                    break;
                default:
                    MemoryMarshal.Write(sample, (float)unit);
                    break;
            }
        }

        return pixel;
    }

    private static PixelBuffer Constant(SizeI size, PixelFormat format, byte[] pixel)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(size.Width, size.Height, format);
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
            pixel.CopyTo(buffer.GetRow(0, y)[(x * pixel.Length)..]);
        return buffer;
    }

    private static void AssertConstant(PixelBuffer result, byte[] pixel, string what)
    {
        PixelFormat format = result.Format;
        bool integer = format.SampleType is SampleType.UInt8 or SampleType.UInt16;
        int sampleBytes = pixel.Length / format.ChannelCount;
        for (int y = 0; y < result.Height; y++)
        {
            ReadOnlySpan<byte> row = result.GetRow(0, y);
            for (int x = 0; x < result.Width; x++)
            {
                ReadOnlySpan<byte> actual = row.Slice(x * pixel.Length, pixel.Length);
                if (integer)
                {
                    Assert.True(actual.SequenceEqual(pixel), $"{what}: pixel ({x}, {y}) changed");
                    continue;
                }

                for (int channel = 0; channel < format.ChannelCount; channel++)
                {
                    double expected = Sample(pixel.AsSpan(channel * sampleBytes), format.SampleType);
                    double value = Sample(actual[(channel * sampleBytes)..], format.SampleType);
                    Assert.True(
                        Math.Abs(value - expected) <= 1e-5 * Math.Abs(expected),
                        $"{what}: channel {channel} of pixel ({x}, {y}) is {value}, not {expected}"
                    );
                }
            }
        }
    }

    private static double Sample(ReadOnlySpan<byte> bytes, SampleType type) =>
        type == SampleType.Float16 ? (double)MemoryMarshal.Read<Half>(bytes) : MemoryMarshal.Read<float>(bytes);

    // The float half of the constant-colour statement; the integer half is Equal_size_copies_and_constants_stay.
    [Fact]
    public void Constant_float_images_stay_within_a_relative_1e5()
    {
        foreach (PixelFormat format in AcceptedFormats(floats: true))
        {
            byte[] pixel = ConstantPixel(format);
            using PixelBuffer source = Constant(new SizeI(37, 29), format, pixel);
            foreach (ResampleFilter filter in AllFilters)
            foreach (SizeI to in new[] { new SizeI(10, 8), new SizeI(60, 45), new SizeI(37, 8) })
            {
                using PixelBuffer result = Resampler.Resize(source, to, new ResampleOptions { Filter = filter }, Ct);
                AssertConstant(result, pixel, $"{format} {filter} to {to}");
            }
        }
    }
}
