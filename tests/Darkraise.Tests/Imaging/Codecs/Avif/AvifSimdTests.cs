using Darkraise.AotTests;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A24 (widths): every AV1 kernel, the decoder's loop restoration filters and film grain blending included, and a whole
// encode give the scalar path's result at 128 and 256 bits.
public sealed class AvifSimdTests
{
    public static TheoryData<string> Kernels => new(KernelNames());

    // The checks of SimdChecks.Avif.cs, which darkraise-aot also runs: scalar, 128 and 256 bits on seeded inputs at
    // depths 8 to 12.
    [Theory]
    [MemberData(nameof(Kernels))]
    public void Widths_agree(string kernel)
    {
        Check check = CheckRegistry.All.Single(c => c.Name == kernel);
        using var context = new CheckContext();

        check.Run(context);
    }

    [Fact]
    public void Every_kernel_is_checked()
    {
        string[] names = KernelNames();

        Assert.Equal(23, names.Length);
        Assert.Contains("simd TransformSimd.RoundShiftArray", names);
        Assert.Contains("simd IntraSimd.Paeth", names);
        Assert.Contains("simd IntraSimd.Interpolate", names);
        Assert.Contains("simd ForwardTransform.Apply", names);
        Assert.Contains("simd InverseTransform.AddTo", names);
        Assert.Contains("simd DistortionSimd.BlockErrorHigh", names);
        Assert.Contains("simd DistortionSimd.Differences", names);
        Assert.Contains("simd CdefSimd.FindDirection", names);
        Assert.Contains("simd CdefSimd.FilterBlock", names);
        Assert.Contains("simd LoopFilterSimd.Filter", names);
        Assert.Contains("simd RestorationSimd.Wiener", names);
        Assert.Contains("simd RestorationSimd.SelfGuided", names);
        Assert.Contains("simd FilmGrainSimd.BlendLuma", names);
        Assert.Contains("simd FilmGrainSimd.BlendChroma", names);
    }

    // abs(INT_MIN) wraps to INT_MIN in libaom and in the vector paths; the scalar sum must not throw.
    [Fact]
    public void Satd_wraps_the_int32_minimum_at_every_width()
    {
        int[] coeff = [int.MinValue, 5, -7, int.MinValue, 1, 2, 3, 4, -9];
        foreach (SimdWidth width in new[] { SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256 })
        {
            using (Av1Simd.Force(width))
                Assert.Equal(unchecked(int.MinValue + 5 + 7 + int.MinValue + 1 + 2 + 3 + 4 + 9), DistortionSimd.Satd(coeff));
        }
    }

    [Theory]
    [InlineData(6)]
    [InlineData(9)]
    public void Encodes_identical_at_every_width(int speed)
    {
        using PixelBuffer image = Image(256, 192);
        var options = new AvifEncoderOptions { Speed = speed, Quality = 55 };

        byte[] scalar = Encode(image, options, SimdWidth.Scalar);
        byte[] narrow = Encode(image, options, SimdWidth.V128);
        byte[] wide = Encode(image, options, SimdWidth.V256);

        Assert.Equal(scalar, narrow);
        Assert.Equal(scalar, wide);
    }

    private static string[] KernelNames() =>
        [
            .. CheckRegistry
                .All.Where(c =>
                    c.Module == "Imaging/Codecs/Avif/Av1/Simd" && c.Name.StartsWith("simd ", StringComparison.Ordinal)
                )
                .Select(c => c.Name),
        ];

    private static byte[] Encode(PixelBuffer image, AvifEncoderOptions options, SimdWidth width)
    {
        using (Av1Simd.Force(width))
            return AvifCodec.EncodeForTest([new EncodeFrame(image)], options, CancellationToken.None).File;
    }

    // Gradients with seeded noise and a sharp-edged square, so smooth, Paeth and directional modes all win somewhere.
    private static PixelBuffer Image(int width, int height)
    {
        var random = new Random(3501);
        var image = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                bool square = x is >= 96 and < 160 && y is >= 64 and < 128;
                row[x * 3] = (byte)(square ? 230 : x + random.Next(-6, 7));
                row[x * 3 + 1] = (byte)(square ? 20 : y + random.Next(-6, 7));
                row[x * 3 + 2] = (byte)((x + y) / 2);
            }
        }
        return image;
    }
}
