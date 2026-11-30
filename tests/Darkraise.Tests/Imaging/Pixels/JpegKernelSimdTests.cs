using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Pixels;

public sealed class JpegKernelSimdTests
{
    [Theory]
    [InlineData("YCbCrToRgb", "Rgb")]
    [InlineData("YCbCrToRgb", "Rgba")]
    [InlineData("YCbCrToRgb", "Bgra")]
    [InlineData("RgbToYCbCr", "Rgb")]
    [InlineData("RgbToYCbCr", "Rgba")]
    [InlineData("RgbToYCbCr", "Bgra")]
    [InlineData("UpsampleH2V1Fancy", "")]
    [InlineData("UpsampleH2V2Fancy", "")]
    [InlineData("DownsampleH2V1", "")]
    [InlineData("DownsampleH2V2", "")]
    public void Vector_paths_equal_scalar(string kernel, string layoutName)
    {
        RgbLayout layout = layoutName.Length == 0 ? RgbLayout.Rgb : Enum.Parse<RgbLayout>(layoutName);
        int pixel = layout == RgbLayout.Rgb ? 3 : 4;
        var random = new Random(11);
        for (int row = 0; row < 100_000; row++)
        {
            int width = random.Next(1, 132);
            switch (kernel)
            {
                case "YCbCrToRgb":
                {
                    byte[] y = Row(random, width),
                        cb = Row(random, width),
                        cr = Row(random, width);
                    AssertSame(
                        width * pixel,
                        (path, output) =>
                        {
                            switch (path)
                            {
                                case 0:
                                    JpegColor.YCbCrToRgbScalar(y, cb, cr, output, width, layout);
                                    break;
                                case 1:
                                    JpegColor.YCbCrToRgbV128(y, cb, cr, output, width, layout);
                                    break;
                                case 2:
                                    JpegColor.YCbCrToRgbV256(y, cb, cr, output, width, layout);
                                    break;
                                default:
                                    JpegColor.YCbCrToRgb(y, cb, cr, output, width, layout);
                                    break;
                            }
                        }
                    );
                    break;
                }
                case "RgbToYCbCr":
                {
                    byte[] rgb = Row(random, width * pixel);
                    AssertSame(
                        width * 3,
                        (path, output) =>
                        {
                            Span<byte> planes = output;
                            Span<byte> y = planes[..width],
                                cb = planes.Slice(width, width),
                                cr = planes.Slice(2 * width, width);
                            switch (path)
                            {
                                case 0:
                                    JpegColor.RgbToYCbCrScalar(rgb, width, layout, y, cb, cr);
                                    break;
                                case 1:
                                    JpegColor.RgbToYCbCrV128(rgb, width, layout, y, cb, cr);
                                    break;
                                case 2:
                                    JpegColor.RgbToYCbCrV256(rgb, width, layout, y, cb, cr);
                                    break;
                                default:
                                    JpegColor.RgbToYCbCr(rgb, width, layout, y, cb, cr);
                                    break;
                            }
                        }
                    );
                    break;
                }
                case "UpsampleH2V1Fancy":
                {
                    byte[] input = Row(random, width);
                    AssertSame(
                        2 * width,
                        (path, output) =>
                        {
                            switch (path)
                            {
                                case 0:
                                    JpegResample.UpsampleH2V1FancyScalar(input, width, output);
                                    break;
                                case 1:
                                    JpegResample.UpsampleH2V1FancyV128(input, width, output);
                                    break;
                                case 2:
                                    JpegResample.UpsampleH2V1FancyV256(input, width, output);
                                    break;
                                default:
                                    JpegResample.UpsampleH2V1Fancy(input, width, output);
                                    break;
                            }
                        }
                    );
                    break;
                }
                case "UpsampleH2V2Fancy":
                {
                    byte[] nearer = Row(random, width),
                        further = Row(random, width);
                    AssertSame(
                        2 * width,
                        (path, output) =>
                        {
                            switch (path)
                            {
                                case 0:
                                    JpegResample.UpsampleH2V2FancyScalar(nearer, further, width, output);
                                    break;
                                case 1:
                                    JpegResample.UpsampleH2V2FancyV128(nearer, further, width, output);
                                    break;
                                case 2:
                                    JpegResample.UpsampleH2V2FancyV256(nearer, further, width, output);
                                    break;
                                default:
                                    JpegResample.UpsampleH2V2Fancy(nearer, further, width, output);
                                    break;
                            }
                        }
                    );
                    break;
                }
                case "DownsampleH2V1":
                {
                    // Inputs from one sample up to two past the pairs, so both the edge extension and full rows occur.
                    byte[] input = Row(random, random.Next(1, (2 * width) + 3));
                    AssertSame(
                        width,
                        (path, output) =>
                        {
                            switch (path)
                            {
                                case 0:
                                    JpegResample.DownsampleH2V1Scalar(input, width, output);
                                    break;
                                case 1:
                                    JpegResample.DownsampleH2V1V128(input, width, output);
                                    break;
                                case 2:
                                    JpegResample.DownsampleH2V1V256(input, width, output);
                                    break;
                                default:
                                    JpegResample.DownsampleH2V1(input, width, output);
                                    break;
                            }
                        }
                    );
                    break;
                }
                default:
                {
                    int length = random.Next(1, (2 * width) + 3);
                    byte[] row0 = Row(random, length),
                        row1 = Row(random, length);
                    AssertSame(
                        width,
                        (path, output) =>
                        {
                            switch (path)
                            {
                                case 0:
                                    JpegResample.DownsampleH2V2Scalar(row0, row1, width, output);
                                    break;
                                case 1:
                                    JpegResample.DownsampleH2V2V128(row0, row1, width, output);
                                    break;
                                case 2:
                                    JpegResample.DownsampleH2V2V256(row0, row1, width, output);
                                    break;
                                default:
                                    JpegResample.DownsampleH2V2(row0, row1, width, output);
                                    break;
                            }
                        }
                    );
                    break;
                }
            }
        }
    }

    // A quarter of the samples saturate at 0 or 255.
    private static byte[] Row(Random random, int length) =>
        [
            .. Enumerable
                .Range(0, length)
                .Select(_ => (byte)(random.Next(4) == 0 ? (random.Next(2) == 0 ? 0 : 255) : random.Next(256))),
        ];

    // Runs paths 0 (scalar), 1 (V128), 2 (V256) and 3 (dispatching) into separate outputs and asserts they agree.
    private static void AssertSame(int length, Action<int, byte[]> run)
    {
        var scalar = new byte[length];
        run(0, scalar);
        for (int path = 1; path < 4; path++)
        {
            var output = new byte[length];
            run(path, output);
            Assert.Equal(scalar, output);
        }
    }
}
