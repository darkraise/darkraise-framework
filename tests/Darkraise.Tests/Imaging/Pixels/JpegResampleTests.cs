using System.Security.Cryptography;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Pixels;

public sealed class JpegResampleTests
{
    private static readonly Dictionary<int, string> Goldens = new()
    {
        [8] = "b2d39c09696714ad31188c96b0112d850ade6d7bab22eb3b5219b7cd80a8b39a",
        [12] = "1eb6dfd25c379a226234e4bd6d0549b38d89e719c674e61b00939268331059ec",
        [16] = "63be3f104b6c6a22d1cab58901c4ea39377e26a8e759be24566ca927520aee31",
    };

    [Theory]
    [InlineData("H2V1Fancy", 8)]
    [InlineData("H1V2Fancy", 8)]
    [InlineData("H2V2Fancy", 8)]
    [InlineData("H2V1Fancy", 12)]
    [InlineData("H1V2Fancy", 12)]
    [InlineData("H2V2Fancy", 12)]
    [InlineData("H2V1Fancy", 16)]
    [InlineData("H1V2Fancy", 16)]
    [InlineData("H2V2Fancy", 16)]
    public void Fancy_upsampling_follows_the_triangle_filter(string method, int bits)
    {
        if (bits == 16)
        {
            // libjpeg-turbo never upsamples 16-bit (lossless) data with the fancy filters.
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Run(
                    method,
                    bits,
                    [
                        [0],
                        [0],
                    ],
                    1
                )
            );
            return;
        }

        int max = (1 << bits) - 1;
        var random = new Random(11);
        for (int row = 0; row < 500; row++)
        {
            int width = random.Next(1, 68);
            bool lower = random.Next(2) == 1;
            int[] nearer = Row(random, width, max);
            int[] further = Row(random, width, max);
            int[] actual = Run(method, bits, [nearer, further], width, lower: lower);

            int Clamped(int[] samples, int i) => samples[Math.Clamp(i, 0, width - 1)];
            int ColumnSum(int i) => (3 * Clamped(nearer, i)) + Clamped(further, i);
            int[] expected = method switch
            {
                "H2V1Fancy" =>
                [
                    .. Enumerable
                        .Range(0, 2 * width)
                        .Select(o =>
                            o % 2 == 0
                                ? ((3 * nearer[o / 2]) + Clamped(nearer, (o / 2) - 1) + 1) >> 2
                                : ((3 * nearer[o / 2]) + Clamped(nearer, (o / 2) + 1) + 2) >> 2
                        ),
                ],
                "H1V2Fancy" => [.. Enumerable.Range(0, width).Select(i => (ColumnSum(i) + (lower ? 2 : 1)) >> 2)],
                _ =>
                [
                    .. Enumerable
                        .Range(0, 2 * width)
                        .Select(o =>
                            o % 2 == 0
                                ? ((3 * ColumnSum(o / 2)) + ColumnSum((o / 2) - 1) + 8) >> 4
                                : ((3 * ColumnSum(o / 2)) + ColumnSum((o / 2) + 1) + 7) >> 4
                        ),
                ],
            };
            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(16)]
    public void Box_and_down_sampling(int bits)
    {
        int max = (1 << bits) - 1;
        var random = new Random(12);
        for (int row = 0; row < 500; row++)
        {
            int length = random.Next(1, 68);
            int[] a = Row(random, length, max);
            int[] b = Row(random, length, max);
            int S(int[] samples, int j) => samples[Math.Min(j, length - 1)];

            int factor = random.Next(1, 5);
            int[] replicated = [.. a.SelectMany(s => Enumerable.Repeat(s, factor))];
            Assert.Equal(replicated, Run("Box", bits, [a], length, factor));

            int outputWidth = ((length + 1) / 2) + random.Next(3);
            int[] pairs = [.. Enumerable.Range(0, outputWidth).Select(k => (S(a, 2 * k) + S(a, (2 * k) + 1) + (k % 2)) >> 1)];
            Assert.Equal(pairs, Run("DownH2V1", bits, [a], outputWidth));
            int[] quads =
            [
                .. Enumerable
                    .Range(0, outputWidth)
                    .Select(k => (S(a, 2 * k) + S(a, (2 * k) + 1) + S(b, 2 * k) + S(b, (2 * k) + 1) + 1 + (k % 2)) >> 2),
            ];
            Assert.Equal(quads, Run("DownH2V2", bits, [a, b], outputWidth));

            int h = random.Next(1, 5),
                v = random.Next(1, 5),
                stride = random.Next(1, 41);
            int boxWidth = random.Next(1, (stride / h) + 3);
            int[] rows = Row(random, v * stride, max);
            int[] box =
            [
                .. Enumerable
                    .Range(0, boxWidth)
                    .Select(k =>
                    {
                        int sum = 0;
                        for (int y = 0; y < v; y++)
                        for (int x = 0; x < h; x++)
                            sum += rows[(y * stride) + Math.Min((k * h) + x, stride - 1)];
                        return (sum + (h * v / 2)) / (h * v);
                    }),
            ];
            Assert.Equal(box, Run("DownBox", bits, [rows], boxWidth, h, v, stride));
        }

        string hash = GoldenHash(bits);
        if (Goldens[bits].Length == 0)
            Assert.Fail($"capture {bits} {hash}");
        Assert.Equal(Goldens[bits], hash);
    }

    private static int[] Row(Random random, int length, int max) =>
        [
            .. Enumerable
                .Range(0, length)
                .Select(_ => random.Next(4) == 0 ? (random.Next(2) == 0 ? 0 : max) : random.Next(0, max + 1)),
        ];

    // Every method the depth has, over fixed rows of widths 1-9 built from 0, the maximum and the values next to them.
    private static string GoldenHash(int bits)
    {
        int max = (1 << bits) - 1;
        int[] pattern = [0, max, 1, max - 1, (max + 1) / 2, max, 0, 3, max - 3];
        var bytes = new List<byte>();
        void Add(int[] samples)
        {
            foreach (int sample in samples)
            {
                bytes.Add((byte)sample);
                if (bits > 8)
                    bytes.Add((byte)(sample >> 8));
            }
        }

        for (int width = 1; width <= 9; width++)
        {
            int[] a = [.. Enumerable.Range(0, width).Select(i => pattern[i])];
            int[] b = [.. Enumerable.Range(0, width).Select(i => pattern[8 - i])];
            if (bits != 16)
            {
                Add(Run("H2V1Fancy", bits, [a], width));
                Add(Run("H1V2Fancy", bits, [a, b], width, lower: false));
                Add(Run("H1V2Fancy", bits, [a, b], width, lower: true));
                Add(Run("H2V2Fancy", bits, [a, b], width));
            }
            Add(Run("Box", bits, [a], width, 1 + (width % 4)));
            Add(Run("DownH2V1", bits, [a], (width / 2) + 2));
            Add(Run("DownH2V2", bits, [a, b], (width / 2) + 2));
            Add(
                Run(
                    "DownBox",
                    bits,
                    [
                        [.. a, .. b, .. a],
                    ],
                    (width / 2) + 1,
                    2,
                    3,
                    width
                )
            );
        }
        return Convert.ToHexString(SHA256.HashData(bytes.ToArray())).ToLowerInvariant();
    }

    // Runs one method at the depth: the scalar entry for the four kernels with vector paths. width is the input width
    // of the upsamplers and the output width of the downsamplers.
    private static int[] Run(
        string method,
        int bits,
        int[][] inputs,
        int width,
        int h = 0,
        int v = 0,
        int stride = 0,
        bool lower = false
    )
    {
        int length = method switch
        {
            "H2V1Fancy" or "H2V2Fancy" => 2 * width,
            "Box" => width * h,
            _ => width,
        };
        if (bits == 8)
        {
            byte[][] input = [.. inputs.Select(plane => plane.Select(value => (byte)value).ToArray())];
            var output = new byte[length];
            switch (method)
            {
                case "H2V1Fancy":
                    JpegResample.UpsampleH2V1FancyScalar(input[0], width, output);
                    break;
                case "H1V2Fancy":
                    JpegResample.UpsampleH1V2Fancy(input[0], input[1], width, lower, output);
                    break;
                case "H2V2Fancy":
                    JpegResample.UpsampleH2V2FancyScalar(input[0], input[1], width, output);
                    break;
                case "Box":
                    JpegResample.UpsampleBox(input[0], width, h, output);
                    break;
                case "DownH2V1":
                    JpegResample.DownsampleH2V1Scalar(input[0], width, output);
                    break;
                case "DownH2V2":
                    JpegResample.DownsampleH2V2Scalar(input[0], input[1], width, output);
                    break;
                default:
                    JpegResample.DownsampleBox(input[0], stride, h, v, width, output);
                    break;
            }
            return [.. output.Select(value => (int)value)];
        }

        ushort[][] wide = [.. inputs.Select(plane => plane.Select(value => (ushort)value).ToArray())];
        var wideOutput = new ushort[length];
        switch (method)
        {
            case "H2V1Fancy":
                JpegResample.UpsampleH2V1Fancy(wide[0], width, wideOutput, bits);
                break;
            case "H1V2Fancy":
                JpegResample.UpsampleH1V2Fancy(wide[0], wide[1], width, lower, wideOutput, bits);
                break;
            case "H2V2Fancy":
                JpegResample.UpsampleH2V2Fancy(wide[0], wide[1], width, wideOutput, bits);
                break;
            case "Box":
                JpegResample.UpsampleBox(wide[0], width, h, wideOutput, bits);
                break;
            case "DownH2V1":
                JpegResample.DownsampleH2V1(wide[0], width, wideOutput, bits);
                break;
            case "DownH2V2":
                JpegResample.DownsampleH2V2(wide[0], wide[1], width, wideOutput, bits);
                break;
            default:
                JpegResample.DownsampleBox(wide[0], stride, h, v, width, wideOutput, bits);
                break;
        }
        return [.. wideOutput.Select(value => (int)value)];
    }
}
