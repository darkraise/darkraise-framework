using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Pixels;
using Darkraise.Video.Av1.Encoding;
using Darkraise.Video.Encoders;
using Darkraise.Video.H264;
using Darkraise.Video.H264.Encoding;
using Darkraise.Video.Vp9;
using Darkraise.Video.Vp9.Encoding;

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
        checks.Add(new("Video/Encoders", "simd SampleMatch.Differences", context => MatchesAgree(context, Match.Differences)));
        checks.Add(new("Video/Encoders", "simd SampleMatch.Squares", context => MatchesAgree(context, Match.Squares)));
        checks.Add(new("Video/Encoders", "simd SampleMatch.Subtract", context => MatchesAgree(context, Match.Subtract)));
        checks.Add(new("Video/Encoders", "simd SampleMatch.Patterns", PatternsAgree));
        checks.Add(new("Video/Vp9/Encoding", "simd Vp9ForwardTransforms.Transform", ForwardTransformsAgree));
        checks.Add(new("Video/Av1/Encoding", "simd Av1ForwardTransforms.Transform", Av1ForwardTransformsAgree));
        checks.Add(new("Video/Vp9/Encoding", "simd Vp9Quantiser.Divide", DividingAgrees));
        checks.Add(new("Video/H264/Encoding", "simd H264Quantiser.TurnSmall", context => H264TurnsAgree(context, 4)));
        checks.Add(new("Video/H264/Encoding", "simd H264Quantiser.TurnLarge", context => H264TurnsAgree(context, 8)));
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

    private enum Match
    {
        Differences,
        Squares,
        Subtract,
    }

    private static void MatchesAgree(CheckContext context, Match what)
    {
        const int Stride = 67,
            Rows = 64;
        Random random = context.Random(94);
        foreach (int most in (int[])[255, 1023])
        {
            foreach (int width in (int[])(what == Match.Differences ? [4, 8, 12, 16, 24, 28, 32, 64] : [4, 8, 16, 32, 64]))
            {
                foreach (int height in (int[])[4, 8, 16, 64])
                {
                    ushort[] a = Samples(),
                        b = Samples();
                    int differences = 0;
                    long squares = 0;
                    var expected = new short[Stride * Rows];
                    for (int row = 0; row < height; row++)
                    {
                        for (int column = 0; column < width; column++)
                        {
                            int at = row * Stride + column,
                                apart = a[at] - b[at];
                            differences += Math.Abs(apart);
                            squares += apart * apart;
                            expected[at] = (short)apart;
                        }
                    }

                    var own = new short[Stride * Rows];
                    if (what == Match.Subtract)
                        SampleMatch.Subtract(a, Stride, b, Stride, own, Stride, width, height);
                    bool isSame = what switch
                    {
                        Match.Differences => SampleMatch.Differences(a, Stride, b, Stride, width, height) == differences,
                        Match.Squares => SampleMatch.Squares(a, Stride, b, Stride, width, height) == squares,
                        _ => own.AsSpan().SequenceEqual(expected),
                    };
                    context.Require(isSame, $"{width} x {height} with samples up to {most} differ");
                }
            }

            ushort[] Samples() =>
                [.. Enumerable.Range(0, Stride * Rows).Select(_ => (ushort)(random.Next(2) == 0 ? most : random.Next(most + 1)))];
        }
    }

    private static void PatternsAgree(CheckContext context)
    {
        const int Stride = 70;
        Random random = context.Random(97);
        foreach (int most in (int[])[255, 1023])
        {
            foreach (int width in (int[])[4, 8, 12, 16, 24, 64])
            {
                foreach (int height in (int[])[4, 8, 32])
                {
                    ushort[] a = Samples(),
                        b = Samples();
                    short[] apart = [.. a.Zip(b, (x, y) => (short)(x - y))];
                    context.Require(
                        SampleMatch.Patterns(a, Stride, b, Stride, width, height) == PatternsOf(apart, Stride, width, height),
                        $"{width} x {height}: another sum of patterns"
                    );
                }
            }

            ushort[] Samples() =>
                [.. Enumerable.Range(0, Stride * 32).Select(_ => (ushort)(random.Next(2) == 0 ? most : random.Next(most + 1)))];
        }
    }

    private static int PatternsOf(short[] differences, int stride, int width, int height)
    {
        int size = ((width | height) & 7) != 0 ? 4 : 8,
            total = 0;
        for (int top = 0; top < height; top += size)
        {
            for (int left = 0; left < width; left += size)
            {
                int sum = 0;
                for (int pattern = 0; pattern < size * size; pattern++)
                {
                    int own = 0;
                    for (int i = 0; i < size * size; i++)
                    {
                        int value = differences[(top + i / size) * stride + left + i % size];
                        own += (System.Numerics.BitOperations.PopCount((uint)(i & pattern)) & 1) == 0 ? value : -value;
                    }

                    sum += Math.Abs(own);
                }

                total += size == 8 ? sum / 2 + 2 >> 2 : sum + 1 >> 2;
            }
        }

        return total;
    }

    // What a decoder makes of the values is what they were made of.
    private static void ForwardTransformsAgree(CheckContext context)
    {
        const int Middle = 512;
        Random random = context.Random(95);
        for (int size = 0; size < 4; size++)
        {
            int width = 4 << size;
            for (int trial = 0; trial < 12; trial++)
            {
                int kind = size == 3 ? 0 : trial % 4;
                short[] differences = [.. Enumerable.Range(0, 32 * width).Select(_ => (short)random.Next(-400, 401))];
                var values = new float[width * width];
                Vp9ForwardTransforms.Transform(differences, 32, values, size, kind);
                int[] whole = new int[1024];
                for (int i = 0; i < values.Length; i++)
                    whole[i] = (int)MathF.Round(values[i]);
                ushort[] samples = new ushort[32 * width];
                samples.AsSpan().Fill(Middle);
                Vp9Transforms.Add(whole, width * width - 1, size, kind, samples, 32, 10);
                for (int i = 0; i < samples.Length; i++)
                {
                    if (i % 32 < width)
                        context.Require(
                            Math.Abs(samples[i] - Middle - differences[i]) <= 2,
                            $"{width} x {width} of kind {kind}: {samples[i] - Middle} instead of {differences[i]}"
                        );
                }
            }
        }
    }

    // The still encoder's transforms are libaom's; these are the same but for rounding.
    private static void Av1ForwardTransformsAgree(CheckContext context)
    {
        const int Stride = 64,
            Allowed = 12;
        Random random = context.Random(97);
        var transforms = new Av1ForwardTransforms();
        foreach (TxSize size in Enum.GetValues<TxSize>())
        {
            int[] own = new int[TxSizes.CodedArea(size)],
                others = new int[own.Length];
            byte[] kinds = [.. CoefficientReader.InterTypes(size, out _)];
            foreach (byte kind in kinds.Length == 0 ? [(byte)TxType.DctDct] : kinds)
            {
                short[] differences = [.. Enumerable.Range(0, Stride * Stride).Select(_ => (short)random.Next(-255, 256))];
                transforms.Transform(differences, Stride, own, size, (TxType)kind);
                ForwardTransform.Apply(differences, Stride, others, size, (TxType)kind, 8);
                for (int i = 0; i < own.Length; i++)
                    context.Require(
                        Math.Abs(own[i] - others[i]) <= Allowed,
                        $"value {i} of {size}, {(TxType)kind}, is {own[i]} instead of {others[i]}"
                    );
            }
        }
    }

    private static void H264TurnsAgree(CheckContext context, int size)
    {
        const int Stride = 16;
        const float Part = 0.3f;
        int[] small = [1, 1, 1, 1, 2, 1, -1, -2, 1, -1, -1, 1, 1, -2, 2, -1],
            large =

            [
                .. (int[])[8, 8, 8, 8, 8, 8, 8, 8],
                .. (int[])[12, 10, 6, 3, -3, -6, -10, -12],
                .. (int[])[8, 4, -4, -8, -8, -4, 4, 8],
                .. (int[])[10, -3, -12, -6, 6, 12, 3, -10],
                .. (int[])[8, -8, -8, 8, 8, -8, -8, 8],
                .. (int[])[6, -12, 3, 10, -10, -3, 12, -6],
                .. (int[])[4, -8, 8, -4, -4, 8, -8, 4],
                .. (int[])[3, -6, 10, -12, 12, -10, 6, -3],
            ];
        Random random = context.Random(98);
        for (int trial = 0; trial < 100; trial++)
        {
            int[] rows = size == 4 ? small : large;
            short[] samples = [.. Enumerable.Range(0, Stride * size).Select(_ => (short)random.Next(-255, 256))];
            float[] turned = new float[size * size];
            if (size == 4)
                H264Quantiser.TurnSmall(samples, Stride, turned, Part);
            else
                H264Quantiser.TurnLarge(samples, Stride, turned, Part);
            ReadOnlySpan<byte> scan = size == 4 ? H264Tables.ZigZag4 : H264Tables.ZigZag8;
            for (int i = 0; i < turned.Length; i++)
            {
                (int down, int across) = (scan[i] / size, scan[i] % size);
                double sum = 0,
                    ofDown = 0,
                    ofAcross = 0;
                for (int j = 0; j < size; j++)
                {
                    ofDown += rows[down * size + j] * rows[down * size + j];
                    ofAcross += rows[across * size + j] * rows[across * size + j];
                    for (int k = 0; k < size; k++)
                        sum += samples[j * Stride + k] * rows[down * size + j] * rows[across * size + k];
                }

                sum *= Part / Math.Sqrt(ofDown * ofAcross);
                context.Require(Math.Abs(turned[i] - sum) < 0.01, $"value {i} of size {size} is {turned[i]} instead of {sum}");
            }
        }
    }

    private static void DividingAgrees(CheckContext context)
    {
        Random random = context.Random(96);
        for (int trial = 0; trial < 200; trial++)
        {
            int size = trial % 4,
                count = 16 << 2 * size,
                order = size << 2 | (size == 3 ? 0 : trial / 4 % 4);
            float mean = random.Next(4, 1000),
                other = random.Next(4, 1000),
                reach = 1 << random.Next(4, 18);
            float[] values = [.. Enumerable.Range(0, count).Select(_ => (random.NextSingle() - 0.5f) * reach)];
            int[] levels = new int[count];
            int last = Vp9Quantiser.Divide(values, levels, mean, other, 0.4f, order, out float energy, out float error);
            ReadOnlySpan<short> places = Vp9Scans.Of(order >> 2, order & 3).Places;
            int expected = 0;
            double sum = 0,
                lost = 0;
            for (int at = 0; at < count; at++)
            {
                int place = places[at];
                float step = place == 0 ? mean : other,
                    value = Math.Abs(values[place]);
                int level = (int)Math.Min(value * (1 / step) + 0.4f, MathF.Floor(short.MaxValue / step));
                context.Require(levels[place] == (values[place] < 0 ? -level : level), $"value {place} of size {size} differs");
                if (level != 0)
                    expected = at + 1;
                sum += (double)value * value;
                lost += Math.Pow(value - (double)level * step, 2);
            }

            context.Require(last == expected, $"the last value is {last} instead of {expected}");
            context.Require(Math.Abs(energy - sum) <= sum * 1e-4, "another sum of squares");
            context.Require(Math.Abs(error - lost) <= lost * 1e-3 + 1e-3, "another error");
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
