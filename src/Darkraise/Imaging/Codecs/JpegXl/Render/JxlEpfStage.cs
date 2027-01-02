// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_epf.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// EPF0Stage, EPF1Stage and EPF2Stage: the edge-preserving filter's passes over the three planes, each sample replaced by
// its neighbours' mean weighted by how alike their surroundings are, against the block's inverse sigma; each row 8, 4
// or 1 samples at a time (JxlSimd.Width). The weight sum is divided exactly: libjxl builds with JXL_HIGH_PRECISION
// (common.h), which selects the division over an approximate reciprocal. A sample of a block left as it is gets its
// input back through a select, so the filter's value for it is computed and dropped.
internal static class JxlEpfStage
{
    // kMinSigma: a block whose inverse sigma is below this is left as it is.
    private const float MinSigma = -3.90524291751269967465540850526868f;

    // sads_off of EPF0: the twelve neighbours, row and column offsets.
    private static ReadOnlySpan<int> Pass0Rows => [-2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1, 2];

    private static ReadOnlySpan<int> Pass0Cols => [0, -1, 0, 1, -2, -1, 1, 2, -1, 0, 1, 0];

    // plus_off: the five samples whose differences make a SAD.
    private static ReadOnlySpan<int> PlusRows => [0, -1, 0, 1, 0];

    private static ReadOnlySpan<int> PlusCols => [0, 0, -1, 0, 1];

    // The passes the frame's iteration count asks for, in the pipeline's order: EPF0 for three, EPF1 for one or more,
    // EPF2 for two or more. sigma holds each block's inverse sigma, xBlocks apart.
    public static void Apply(
        JxlLoopFilter filter,
        float[] sigma,
        int xBlocks,
        float[][] planes,
        int width,
        int height,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        if (filter.EpfIterations < 1)
        {
            return;
        }

        // One set of bands for every pass, as large as the first pass's border needs.
        long size = JxlStageBorders.BandSize(width, height, filter.EpfIterations >= 3 ? 3 : 2);
        var input = new float[3][];
        for (int c = 0; c < input.Length; c++)
        {
            input[c] = budget.Allocate<float>(size, "filter band");
        }

        if (filter.EpfIterations >= 3)
        {
            Run(0, filter, sigma, xBlocks, planes, width, height, input, cancellationToken);
        }

        Run(1, filter, sigma, xBlocks, planes, width, height, input, cancellationToken);
        if (filter.EpfIterations >= 2)
        {
            Run(2, filter, sigma, xBlocks, planes, width, height, input, cancellationToken);
        }

        foreach (float[] plane in input)
        {
            budget.Release(plane);
        }
    }

    // One pass over the planes' rows from first on, whose input copies start there and carry the pass's border (3, 2 or 1); sm is the pass's SAD multiplier and
    // bsm the one of a block's border samples.
    public static void Filter(
        int pass,
        float[][] input,
        float[][] planes,
        int width,
        int height,
        float[] sigma,
        int xBlocks,
        float sm,
        float bsm,
        float[] channelScale,
        CancellationToken cancellationToken,
        int first = 0
    )
    {
        SimdWidth simd = JxlSimd.Width;
        var row = new Row(pass, input, planes, width, sigma, sm, bsm, channelScale, first);
        for (int y = first; y < first + height; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Epf, y, cancellationToken);
            int rowSigma = (y / 8) * xBlocks;
            int x = 0;
            if (simd == SimdWidth.V256)
            {
                x = row.Run<JxlLane256>(y, rowSigma, x);
            }

            if (simd != SimdWidth.Scalar)
            {
                x = row.Run<JxlLane128>(y, rowSigma, x);
            }

            row.Run<JxlScalarLane>(y, rowSigma, x);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Run(
        int pass,
        JxlLoopFilter filter,
        float[] sigma,
        int xBlocks,
        float[][] planes,
        int width,
        int height,
        float[][] input,
        CancellationToken cancellationToken
    )
    {
        int border = 3 - pass;
        float sm = pass switch
        {
            0 => (float)(filter.EpfPass0SigmaScale * 1.65),
            1 => 1.65f,
            _ => (float)(filter.EpfPass2SigmaScale * 1.65),
        };
        float bsm = sm * filter.EpfBorderSadMul;
        for (int first = 0; first < height; first += JxlStageBorders.BandRows)
        {
            for (int c = 0; c < input.Length; c++)
            {
                JxlStageBorders.PadBand(planes[c], width, height, border, first, input[c]);
            }

            int rows = Math.Min(JxlStageBorders.BandRows, height - first);
            Filter(pass, input, planes, width, rows, sigma, xBlocks, sm, bsm, filter.EpfChannelScale, cancellationToken, first);
        }
    }

    // The SAD multiplier of a sample: the border one on a block's first and last rows and columns.
    private static float SadMul(int x, int y, float sm, float bsm) => y % 8 is 0 or 7 || x % 8 is 0 or 7 ? bsm : sm;

    private readonly struct Row(
        int pass,
        float[][] input,
        float[][] planes,
        int width,
        float[] sigma,
        float sm,
        float bsm,
        float[] channelScale,
        int first
    )
    {
        private readonly int _border = 3 - pass;
        private readonly int _stride = width + (2 * (3 - pass));

        // The row's samples from x while a whole lane fits; returns where it stopped.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public int Run<T>(int y, int rowSigma, int x)
            where T : unmanaged, IJxlLane<T>
        {
            // A lane starts at a multiple of its width, so its samples belong to one block.
            Span<float> multipliers = stackalloc float[8];
            for (int i = 0; i < 8; i++)
                multipliers[i] = SadMul(i, y, sm, bsm);
            for (; x + T.Count <= width; x += T.Count)
            {
                float blockSigma = sigma[rowSigma + (x / 8)];
                int o = ((y - first + _border) * _stride) + x + _border;
                if (blockSigma < MinSigma)
                {
                    for (int c = 0; c < 3; c++)
                        Put(Get<T>(input[c], o), planes[c], (y * width) + x);
                    continue;
                }

                T invSigma = T.Splat(blockSigma) * T.Load(multipliers[(x % 8)..]);
                var sum = pass switch
                {
                    0 => Pass0<T>(o, invSigma),
                    1 => Pass1<T>(o, invSigma),
                    _ => Pass2<T>(o, invSigma),
                };
                Store(sum, (y * width) + x);
            }

            return x;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private Sum<T> Pass0<T>(int center, T invSigma)
            where T : unmanaged, IJxlLane<T>
        {
            // Read once: a Debug build allocates on every read of a constant-data span property.
            ReadOnlySpan<int> rows = Pass0Rows,
                cols = Pass0Cols,
                plusRows = PlusRows,
                plusCols = PlusCols;
            Span<T> sads = stackalloc T[12];
            sads.Fill(T.Splat(0));
            for (int c = 0; c < 3; c++)
            {
                float[] p = input[c];
                T scale = T.Splat(channelScale[c]);
                for (int i = 0; i < 12; i++)
                {
                    int neighbour = center + (rows[i] * _stride) + cols[i];
                    T sad = T.Splat(0);
                    for (int k = 0; k < 5; k++)
                    {
                        int offset = (plusRows[k] * _stride) + plusCols[k];
                        sad += T.Abs(Get<T>(p, center + offset) - Get<T>(p, neighbour + offset));
                    }

                    sads[i] = T.MulAdd(sad, scale, sads[i]);
                }
            }

            var sum = new Sum<T>(input, center);
            for (int i = 0; i < 12; i++)
            {
                int neighbour = center + (rows[i] * _stride) + cols[i];
                sum.Add(input, neighbour, Weight(sads[i], invSigma));
            }

            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private Sum<T> Pass1<T>(int o, T invSigma)
            where T : unmanaged, IJxlLane<T>
        {
            int s = _stride;
            T sad0 = T.Splat(0);
            T sad1 = T.Splat(0);
            T sad2 = T.Splat(0);
            T sad3 = T.Splat(0);
            for (int c = 0; c < 3; c++)
            {
                // pXY: column x - 2, row y - 2 around the sample (p22).
                float[] p = input[c];
                T p20 = Get<T>(p, o - (2 * s));
                T p21 = Get<T>(p, o - s);
                T p11 = Get<T>(p, o - s - 1);
                T p31 = Get<T>(p, o - s + 1);
                T p02 = Get<T>(p, o - 2);
                T p12 = Get<T>(p, o - 1);
                T p22 = Get<T>(p, o);
                T p32 = Get<T>(p, o + 1);
                T p42 = Get<T>(p, o + 2);
                T p13 = Get<T>(p, o + s - 1);
                T p23 = Get<T>(p, o + s);
                T p33 = Get<T>(p, o + s + 1);
                T p24 = Get<T>(p, o + (2 * s));
                T sad0c = T.Abs(p20 - p21);
                T sad1c = T.Abs(p11 - p21);
                T sad2c = T.Abs(p31 - p21);
                sad1c += T.Abs(p02 - p12);
                sad0c += T.Abs(p11 - p12);
                T t = T.Abs(p12 - p22);
                sad1c += t;
                sad2c += t;
                t = T.Abs(p22 - p21);
                T sad3c = t;
                sad0c += t;
                sad0c += T.Abs(p31 - p32);
                t = T.Abs(p22 - p32);
                sad1c += t;
                sad2c += t;
                sad2c += T.Abs(p42 - p32);
                sad3c += T.Abs(p13 - p12);
                t = T.Abs(p22 - p23);
                sad0c += t;
                sad3c += t;
                sad1c += T.Abs(p13 - p23);
                sad2c += T.Abs(p33 - p23);
                sad3c += T.Abs(p33 - p32);
                sad3c += T.Abs(p24 - p23);
                T scale = T.Splat(channelScale[c]);
                sad0 = T.MulAdd(sad0c, scale, sad0);
                sad1 = T.MulAdd(sad1c, scale, sad1);
                sad2 = T.MulAdd(sad2c, scale, sad2);
                sad3 = T.MulAdd(sad3c, scale, sad3);
            }

            var sum = new Sum<T>(input, o);
            sum.Add(input, o - s, Weight(sad0, invSigma));
            sum.Add(input, o - 1, Weight(sad1, invSigma));
            sum.Add(input, o + 1, Weight(sad2, invSigma));
            sum.Add(input, o + s, Weight(sad3, invSigma));
            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private Sum<T> Pass2<T>(int o, T invSigma)
            where T : unmanaged, IJxlLane<T>
        {
            int s = _stride;
            T scaleX = T.Splat(channelScale[0]);
            T scaleY = T.Splat(channelScale[1]);
            T scaleB = T.Splat(channelScale[2]);
            var sum = new Sum<T>(input, o);
            T rx = sum.X;
            T ry = sum.Y;
            T rb = sum.B;
            foreach (int n in (ReadOnlySpan<int>)[o - s, o - 1, o + 1, o + s])
            {
                T sad = T.Abs(Get<T>(input[0], n) - rx) * scaleX;
                sad = T.MulAdd(T.Abs(Get<T>(input[1], n) - ry), scaleY, sad);
                sad = T.MulAdd(T.Abs(Get<T>(input[2], n) - rb), scaleB, sad);
                sum.Add(input, n, Weight(sad, invSigma));
            }

            return sum;
        }

        private void Store<T>(Sum<T> sum, int at)
            where T : unmanaged, IJxlLane<T>
        {
            T inverse = T.Splat(1.0f) / sum.W;
            Put(sum.X * inverse, planes[0], at);
            Put(sum.Y * inverse, planes[1], at);
            Put(sum.B * inverse, planes[2], at);
        }
    }

    // AddPixel's running weight and weighted sums, started from the centre sample at weight one.
    private struct Sum<T>(float[][] input, int center)
        where T : unmanaged, IJxlLane<T>
    {
        public T W = T.Splat(1);
        public T X = Get<T>(input[0], center);
        public T Y = Get<T>(input[1], center);
        public T B = Get<T>(input[2], center);

        public void Add(float[][] samples, int at, T weight)
        {
            W += weight;
            X = T.MulAdd(weight, Get<T>(samples[0], at), X);
            Y = T.MulAdd(weight, Get<T>(samples[1], at), Y);
            B = T.MulAdd(weight, Get<T>(samples[2], at), B);
        }
    }

    // Weight: max(0, sad * invSigma + 1).
    private static T Weight<T>(T sad, T invSigma)
        where T : unmanaged, IJxlLane<T> => T.Max(T.MulAdd(sad, invSigma, T.Splat(1.0f)), T.Splat(0f));

    private static T Get<T>(float[] array, int offset)
        where T : unmanaged, IJxlLane<T> => T.Load(array.AsSpan(offset));

    private static void Put<T>(T value, float[] array, int offset)
        where T : unmanaged, IJxlLane<T> => T.Store(value, array.AsSpan(offset));
}
