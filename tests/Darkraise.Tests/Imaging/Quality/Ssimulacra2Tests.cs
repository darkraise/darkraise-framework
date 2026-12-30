using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Quality;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Quality;

// The expected scores are what the ssimulacra2 of libjxl 0.11.2's release prints for PNG files of the same pictures.
public sealed class Ssimulacra2Tests
{
    [Theory]
    [InlineData("graphic.ppm", "cleared", 86.75843268)]
    [InlineData("graphic.ppm", "shifted", -26.30578184)]
    [InlineData("graphic.ppm", "blocks", -63.85272655)]
    [InlineData("graphic.ppm", "greener", 91.86715116)]
    [InlineData("photo.ppm", "cleared", 83.20249826)]
    [InlineData("photo.ppm", "greener", 94.56402133)]
    [InlineData("odd.ppm", "cleared", 54.11896204)]
    [InlineData("odd.ppm", "greener", 95.50077105)]
    [InlineData("wide.ppm", "cleared", 95.90855857)]
    [InlineData("rgb16.ppm", "cleared", 35.28205191)]
    [InlineData("rgb16.ppm", "greener", 96.16178126)]
    public void A_score_is_the_reference_tools(string picture, string distortion, double expected) =>
        Ssimulacra2Pictures.CheckScore($"conformance/jpeg-xl-encode/cases/{picture}", distortion, expected);

    [Theory]
    [InlineData("photo.ppm")]
    [InlineData("rgb16.ppm")]
    public void Equal_pictures_score_exactly_100(string picture)
    {
        using PixelBuffer original = Ssimulacra2Pictures.Load($"conformance/jpeg-xl-encode/cases/{picture}");

        Assert.Equal(100.0, Ssimulacra2.Score(original, original));
    }

    [Fact]
    public void A_stronger_distortion_scores_lower()
    {
        using PixelBuffer original = Ssimulacra2Pictures.Load("conformance/jpeg-xl-encode/cases/photo.ppm");
        double[] scores =
        [
            .. new[] { 1, 2, 3, 4, 5, 6 }.Select(bits =>
            {
                using PixelBuffer distorted = Ssimulacra2Pictures.ClearLowBits(original, bits);
                return Ssimulacra2.Score(original, distorted);
            }),
        ];

        Assert.Equal(scores.OrderDescending(), scores);
        Assert.Equal(scores.Length, scores.Distinct().Count());
    }

    [Fact]
    public void Pictures_the_metric_cannot_compare_are_refused()
    {
        using var picture = PixelBuffer.Allocate(16, 16, PixelFormat.Rgb8);
        using var narrower = PixelBuffer.Allocate(15, 16, PixelFormat.Rgb8);
        using var small = PixelBuffer.Allocate(16, 7, PixelFormat.Rgb8);
        using var gray = PixelBuffer.Allocate(16, 16, PixelFormat.Gray8);

        Assert.Throws<ArgumentException>(() => Ssimulacra2.Score(picture, narrower));
        Assert.Throws<ArgumentException>(() => Ssimulacra2.Score(small, small));
        Assert.Throws<ArgumentException>(() => Ssimulacra2.Score(picture, gray));
    }
}

[Corpus]
public sealed class Ssimulacra2PhotographTests
{
    [Theory]
    [InlineData("kodim05", "cleared", 87.16926187)]
    [InlineData("kodim05", "shifted", 2.19665026)]
    [InlineData("kodim05", "blocks", -59.24380831)]
    [InlineData("kodim05", "greener", 91.25836487)]
    [InlineData("kodim09", "cleared", 81.65868576)]
    [InlineData("kodim09", "shifted", 19.29820296)]
    [InlineData("kodim09", "blocks", -36.82543122)]
    [InlineData("kodim09", "greener", 92.08634269)]
    [InlineData("kodim13", "cleared", 86.75140853)]
    [InlineData("kodim13", "shifted", 0.69568091)]
    [InlineData("kodim13", "blocks", -60.60895440)]
    [InlineData("kodim13", "greener", 89.75056555)]
    public void A_score_is_the_reference_tools(string picture, string distortion, double expected) =>
        Ssimulacra2Pictures.CheckScore($"benchmark/png/images/{picture}.png", distortion, expected);
}

internal static class Ssimulacra2Pictures
{
    // Every step but the last power is exact arithmetic of floats and doubles, so only the printed digits are missing.
    private const double Limit = 0.000001;

    public static void CheckScore(string asset, string distortion, double expected)
    {
        using PixelBuffer original = Load(asset);
        using PixelBuffer distorted = Distort(original, distortion);

        Assert.Equal(expected, Ssimulacra2.Score(original, distorted), Limit);
    }

    public static PixelBuffer Load(string asset) =>
        CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromFile(VerificationAssets.Path(asset)));

    public static PixelBuffer Distort(PixelBuffer picture, string distortion) =>
        distortion switch
        {
            "cleared" => ClearLowBits(picture, 3),
            "shifted" => Change(picture, (samples, x, y, channel) => samples(Math.Max(x - 1, 0), y, channel)),
            "blocks" => Change(picture, (samples, x, y, channel) => BlockMean(picture, samples, x & ~7, y & ~7, channel)),
            "greener" => Change(
                picture,
                (samples, x, y, channel) => samples(x, y, channel) + (channel == 1 ? 4 * (Maximum(picture) / 255) : 0)
            ),
            _ => throw new ArgumentException(distortion, nameof(distortion)),
        };

    // The low bits of eight; a 16-bit sample loses the same share of its range.
    public static PixelBuffer ClearLowBits(PixelBuffer picture, int bits)
    {
        int low = Maximum(picture) >> (8 - bits);
        return Change(picture, (samples, x, y, channel) => samples(x, y, channel) & ~low);
    }

    private static int BlockMean(PixelBuffer picture, Func<int, int, int, int> samples, int left, int top, int channel)
    {
        int right = Math.Min(left + 8, picture.Width),
            bottom = Math.Min(top + 8, picture.Height),
            sum = 0;
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                sum += samples(x, y, channel);
            }
        }

        return sum / ((right - left) * (bottom - top));
    }

    private static int Maximum(PixelBuffer picture) => picture.Format == PixelFormat.Rgb16 ? 65535 : 255;

    private static PixelBuffer Change(PixelBuffer picture, Func<Func<int, int, int, int>, int, int, int, int> sample)
    {
        bool wide = picture.Format == PixelFormat.Rgb16;
        var changed = PixelBuffer.Allocate(picture.Width, picture.Height, picture.Format);
        for (int y = 0; y < picture.Height; y++)
        {
            for (int x = 0; x < picture.Width; x++)
            {
                for (int channel = 0; channel < 3; channel++)
                {
                    int value = Math.Min(sample(Read, x, y, channel), Maximum(picture));
                    if (wide)
                    {
                        MemoryMarshal.Cast<byte, ushort>(changed.GetRow(0, y))[(x * 3) + channel] = (ushort)value;
                    }
                    else
                    {
                        changed.GetRow(0, y)[(x * 3) + channel] = (byte)value;
                    }
                }
            }
        }

        return changed;

        int Read(int x, int y, int channel)
        {
            int index = (x * 3) + channel;
            return wide ? MemoryMarshal.Cast<byte, ushort>(picture.GetRow(0, y))[index] : picture.GetRow(0, y)[index];
        }
    }
}
