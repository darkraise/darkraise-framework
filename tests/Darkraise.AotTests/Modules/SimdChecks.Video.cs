using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.Video.H264;
using Darkraise.Video.Vp9;

namespace Darkraise.AotTests.Modules;

// What VP9 takes 16 samples at a time where a processor can: with narrower vectors it is the same. H.264 takes eight at a time, or one.
internal static partial class SimdChecks
{
    private const string Vp9Module = "Video/Vp9";

    private static void RegisterVideo(List<Check> checks)
    {
        checks.Add(new(Vp9Module, "simd Vp9Motion.Filter", FilterAgrees));
        checks.Add(new(Vp9Module, "simd Vp9Transforms.Add", TransformsAgree));
        checks.Add(new("Video/H264", "simd H264EdgeFilter.Smooth", EdgesAgree));
    }

    private static void FilterAgrees(CheckContext context)
    {
        const int Stride = 80,
            Rows = 24,
            Start = 8 * Stride + 3;
        short[][] kernels =
        [
            [-1, 6, -19, 78, 78, -19, 6, -1],
            [0, 0, 0, 0, 128, 0, 0, 0],
            [-3, 9, -27, 118, 47, -19, 6, -3],
        ];
        Random random = context.Random(91);
        foreach (int most in (int[])[255, 1023, 4095])
        {
            ushort[] from =
            [
                .. Enumerable.Range(0, Stride * Rows).Select(_ => (ushort)(random.Next(3) == 0 ? most : random.Next(most + 1))),
            ];
            ushort[] before = [.. Enumerable.Range(0, Stride * Rows).Select(_ => (ushort)random.Next(most + 1))];
            foreach (short[] kernel in kernels)
            {
                foreach (int width in (int[])[4, 8, 16, 32, 64])
                {
                    foreach (int step in (int[])[1, Stride])
                    {
                        foreach (bool isSecond in (bool[])[false, true])
                        {
                            ushort[] expected = [.. before];
                            for (int row = 0; row < 8; row++)
                            {
                                for (int column = 0; column < width; column++)
                                {
                                    int at = row * Stride + column,
                                        sum = 64;
                                    for (int i = 0; i < 8; i++)
                                        sum += kernel[i] * from[Start + at + (i - 3) * step];
                                    sum = Math.Clamp(sum >> 7, 0, most);
                                    expected[at] = (ushort)(isSecond ? expected[at] + sum + 1 >> 1 : sum);
                                }
                            }

                            foreach (SimdWidth vectors in SimdHarness.Widths)
                            {
                                ushort[] own = [.. before];
                                Vp9Motion.Filter(
                                    from,
                                    Start,
                                    Stride,
                                    step,
                                    own,
                                    0,
                                    Stride,
                                    width,
                                    8,
                                    kernel,
                                    isSecond,
                                    most,
                                    vectors
                                );
                                context.Require(
                                    own.AsSpan().SequenceEqual(expected),
                                    $"{vectors}: {width} samples up to {most} differ"
                                );
                            }
                        }
                    }
                }
            }
        }
    }

    private static void TransformsAgree(CheckContext context)
    {
        Random random = context.Random(92);
        foreach (int depth in (int[])[8, 12])
        {
            for (int size = 0; size < 4; size++)
            {
                int width = 4 << size;
                for (int trial = 0; trial < 24; trial++)
                {
                    int kind = size == 3 ? 0 : trial % 4,
                        rows = 1 << random.Next(size + 3),
                        columns = 1 << random.Next(size + 3),
                        used = 0;
                    int[] values = new int[1024];
                    for (int column = 0; column < columns; column++)
                    {
                        for (int row = 0; row < rows; row++)
                        {
                            int at = column * width + row;
                            values[at] = random.Next(-1 << depth, 1 << depth);
                            used |= at;
                        }
                    }

                    ushort[] before = [.. Enumerable.Range(0, 1024).Select(_ => (ushort)random.Next(1 << depth))];
                    ushort[]? expected = null;
                    foreach (SimdWidth vectors in SimdHarness.Widths)
                    {
                        int[] own = [.. values];
                        ushort[] samples = [.. before];
                        Vp9Transforms.Add(own, used, size, kind, samples, 32, depth, vectors);
                        expected ??= samples;
                        context.Require(
                            samples.AsSpan().SequenceEqual(expected),
                            $"{vectors}: {width} x {width} of kind {kind} differs"
                        );
                        context.Require(!own.AsSpan().ContainsAnyExcept(0), $"{vectors}: {width} x {width} leaves values");
                    }
                }
            }
        }
    }

    private static void EdgesAgree(CheckContext context)
    {
        const int Stride = 24,
            Lines = 16,
            Side = 8;
        Random random = context.Random(93);
        for (int trial = 0; trial < 4000; trial++)
        {
            int scale = trial % 3 * 2,
                middle = random.Next(256 << scale),
                spread = 1 + random.Next(24 << scale),
                most = (256 << scale) - 1;
            bool isDown = random.Next(2) == 0,
                isStrongest = random.Next(3) == 0;
            var edge = new H264EdgeFilter.Edge(
                random.Next(16, 52),
                random.Next(4, 256) << scale,
                random.Next(2, 19) << scale,
                scale,
                random.Next(2) == 0
            );
            ushort[] expected =
            [
                .. Enumerable
                    .Range(0, Stride * Stride)
                    .Select(_ => (ushort)Math.Clamp(middle + random.Next(-spread, spread), 0, most)),
            ];
            ushort[] own = [.. expected];
            byte[] strengths = [.. Enumerable.Range(0, Lines).Select(_ => (byte)(isStrongest ? 4 : random.Next(4)))];
            (int at, int across, int along) = isDown ? (Side * Stride, Stride, 1) : (Side, 1, Stride);
            H264EdgeFilter.Smooth(own, at, across, along, strengths, edge);
            for (int i = 0; i < Lines; i++)
                H264EdgeFilter.Smooth(expected, at + i * along, across, along, strengths.AsSpan(i, 1), edge);
            context.Require(own.AsSpan().SequenceEqual(expected), $"trial {trial}: eight lines at a time differ");
        }
    }
}
