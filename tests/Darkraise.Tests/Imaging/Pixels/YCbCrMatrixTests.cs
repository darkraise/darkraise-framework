using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Pixels;

public sealed class YCbCrMatrixTests
{
    public static TheoryData<string, bool, int, int> Configurations()
    {
        var data = new TheoryData<string, bool, int, int>();
        foreach (string standard in Enum.GetNames<YCbCrStandard>())
        foreach (bool fullRange in new[] { true, false })
        foreach (int bits in new[] { 8, 10, 12, 16 })
        foreach (int outputBits in new[] { 8, 16 })
            data.Add(standard, fullRange, bits, outputBits);
        return data;
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void Within_one_of_the_double_reference(string standardName, bool fullRange, int bits, int outputBits)
    {
        YCbCrStandard standard = Enum.Parse<YCbCrStandard>(standardName);
        int max = (1 << bits) - 1,
            center = 1 << (bits - 1),
            outputMax = (1 << outputBits) - 1;
        var random = new Random(12);
        const int count = 20_000;
        ushort[] y = Samples(random, count, max),
            cb = Samples(random, count, max),
            cr = Samples(random, count, max);

        int[] rgba = Run(0, y, cb, cr, bits, standard, fullRange, outputBits, alpha: true);
        int[] rgb = Run(0, y, cb, cr, bits, standard, fullRange, outputBits, alpha: false);
        for (int i = 0; i < count; i++)
        {
            int[] expected = Reference(y[i], cb[i], cr[i], bits, standard, fullRange, outputMax);
            for (int c = 0; c < 3; c++)
            {
                if (Math.Abs(rgba[(4 * i) + c] - expected[c]) > 1)
                    Assert.Fail(
                        $"({y[i]}, {cb[i]}, {cr[i]}) channel {c}: {rgba[(4 * i) + c]}, the reference rounds to {expected[c]}"
                    );
                Assert.Equal(rgba[(4 * i) + c], rgb[(3 * i) + c]);
            }
            Assert.Equal(outputMax, rgba[(4 * i) + 3]);
        }

        int black = fullRange ? 0 : 16 << (bits - 8),
            white = fullRange ? max : 235 << (bits - 8);
        int[] ends = Run(
            0,
            [(ushort)black, (ushort)white],
            [(ushort)center, (ushort)center],
            [(ushort)center, (ushort)center],
            bits,
            standard,
            fullRange,
            outputBits,
            alpha: false
        );
        int[] blackAndWhite = [0, 0, 0, outputMax, outputMax, outputMax];
        Assert.Equal(blackAndWhite, ends);

        ushort[] every = [.. Enumerable.Range(0, max + 1).Select(v => (ushort)v)];
        ushort[] neutral = [.. Enumerable.Repeat((ushort)center, max + 1)];
        int[] gray = Run(0, every, neutral, neutral, bits, standard, fullRange, outputBits, alpha: false);
        for (int i = 0; i <= max; i++)
        {
            if (gray[3 * i] != gray[(3 * i) + 1] || gray[3 * i] != gray[(3 * i) + 2])
                Assert.Fail($"Y {i} with neutral chroma gives ({gray[3 * i]}, {gray[(3 * i) + 1]}, {gray[(3 * i) + 2]})");
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void Vector_paths_equal_scalar(int outputBits)
    {
        var random = new Random(12);
        for (int row = 0; row < 100_000; row++)
        {
            int width = random.Next(1, 68);
            var standard = (YCbCrStandard)random.Next(3);
            bool fullRange = random.Next(2) == 0;
            bool alpha = random.Next(2) == 0;
            int bits = random.Next(8, 17);
            // One row in eight carries samples above the depth's maximum, which every path masks alike.
            int max = random.Next(8) == 0 ? ushort.MaxValue : (1 << bits) - 1;
            ushort[] y = Samples(random, width, max),
                cb = Samples(random, width, max),
                cr = Samples(random, width, max);
            int[] scalar = Run(0, y, cb, cr, bits, standard, fullRange, outputBits, alpha);
            for (int path = 1; path < 4; path++)
            {
                int[] output = Run(path, y, cb, cr, bits, standard, fullRange, outputBits, alpha);
                if (!output.AsSpan().SequenceEqual(scalar))
                    Assert.Fail(
                        $"Row {row}: path {path} differs from scalar ({standard}, full range {fullRange}, {bits} bits, width {width}, alpha {alpha})"
                    );
            }
        }
    }

    // An eighth of the samples sit at 0 or the maximum.
    private static ushort[] Samples(Random random, int length, int max) =>
        [
            .. Enumerable
                .Range(0, length)
                .Select(_ => (ushort)(random.Next(8) == 0 ? (random.Next(2) == 0 ? 0 : max) : random.Next(max + 1))),
        ];

    // Path 0 is scalar, 1 V128, 2 V256 and 3 the dispatching entry point.
    private static int[] Run(
        int path,
        ushort[] y,
        ushort[] cb,
        ushort[] cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        int outputBits,
        bool alpha
    )
    {
        int width = y.Length;
        int length = width * (alpha ? 4 : 3);
        if (outputBits == 8)
        {
            var output = new byte[length];
            switch (path)
            {
                case 0:
                    YCbCrMatrix.ConvertScalar(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                    break;
                case 1:
                    YCbCrMatrix.ConvertV128(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                    break;
                case 2:
                    YCbCrMatrix.ConvertV256(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                    break;
                default:
                    YCbCrMatrix.Convert(y, cb, cr, bits, standard, fullRange, output, width, alpha);
                    break;
            }
            return [.. output.Select(v => (int)v)];
        }
        var wide = new ushort[length];
        switch (path)
        {
            case 0:
                YCbCrMatrix.ConvertScalar(y, cb, cr, bits, standard, fullRange, wide, width, alpha);
                break;
            case 1:
                YCbCrMatrix.ConvertV128(y, cb, cr, bits, standard, fullRange, wide, width, alpha);
                break;
            case 2:
                YCbCrMatrix.ConvertV256(y, cb, cr, bits, standard, fullRange, wide, width, alpha);
                break;
            default:
                YCbCrMatrix.Convert(y, cb, cr, bits, standard, fullRange, wide, width, alpha);
                break;
        }
        return [.. wide.Select(v => (int)v)];
    }

    // ITU-T H.273's full- and narrow-range quantization inverted, with each standard's Kr and Kb.
    private static int[] Reference(int y, int cb, int cr, int bits, YCbCrStandard standard, bool fullRange, int outputMax)
    {
        (double kr, double kb) = standard switch
        {
            YCbCrStandard.Bt601 => (0.299, 0.114),
            YCbCrStandard.Bt709 => (0.2126, 0.0722),
            _ => (0.2627, 0.0593),
        };
        double kg = 1 - kr - kb;
        double scale = 1 << (bits - 8),
            center = 1 << (bits - 1),
            full = (1 << bits) - 1;
        double luma = fullRange ? y / full : (y - (16 * scale)) / (219 * scale);
        double chromaRange = fullRange ? full : 224 * scale;
        double pb = (cb - center) / chromaRange,
            pr = (cr - center) / chromaRange;
        double r = luma + (2 * (1 - kr) * pr);
        double g = luma - (2 * kb * (1 - kb) / kg * pb) - (2 * kr * (1 - kr) / kg * pr);
        double b = luma + (2 * (1 - kb) * pb);
        return [Quantize(r), Quantize(g), Quantize(b)];

        int Quantize(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * outputMax);
    }
}
