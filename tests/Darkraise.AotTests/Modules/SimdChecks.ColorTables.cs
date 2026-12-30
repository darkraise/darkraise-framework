using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The colour tables have one body, in 128-bit vectors at every width, so each is held to the scalar arithmetic it
// stands for: the curves and the matrix, an interpolation written out here, and the linked stages.
internal static partial class SimdChecks
{
    private const string ColorTablesModule = "Imaging/Color/Icc";

    private static void RegisterColorTables(List<Check> checks)
    {
        checks.Add(new(ColorTablesModule, "simd MatrixTable8.Build", MatrixTable));
        checks.Add(new(ColorTablesModule, "simd MatrixTable8.Transform", MatrixTable));
        checks.Add(new(ColorTablesModule, "simd FastTable8.Transform", FastTable));
        checks.Add(new(ColorTablesModule, "simd GridTable16.Build", GridTable));
        checks.Add(new(ColorTablesModule, "simd GridTable16.Transform", GridTable));
    }

    private static void MatrixTable(CheckContext context)
    {
        Matrix3 matrix = Matrix3.DisplayP3ToXyz.Inverse().Multiply(Matrix3.AdobeRgbToXyz);
        ToneCurveSet[] curves = [ToneCurveSet.Srgb, ToneCurveSet.Uniform(new GammaToneCurve(2.2f))];
        byte[] source = new byte[3 * 20_000];
        context.Random(2601).NextBytes(source);
        for (int i = 0; i < 768; i++)
            source[i] = (byte)(i / 3); // every gray

        foreach (ToneCurveSet from in curves)
        foreach (ToneCurveSet to in curves)
        {
            byte[] result = new byte[source.Length];
            MatrixTable8 table = MatrixTable8.Build(from, matrix, to)!;
            table.Transform(source, 3, [0, 1, 2], result, 3, [2, 1, 0], source.Length / 3);
            for (int i = 0; i < source.Length; i += 3)
            {
                matrix.Apply(
                    from.Red.ToLinear(source[i] / 255f),
                    from.Green.ToLinear(source[i + 1] / 255f),
                    from.Blue.ToLinear(source[i + 2] / 255f),
                    out float r,
                    out float g,
                    out float b
                );
                if (
                    result[i + 2] != Depth8.FromUnit(to.Red.FromLinear(Math.Clamp(r, 0f, 1f)))
                    || result[i + 1] != Depth8.FromUnit(to.Green.FromLinear(Math.Clamp(g, 0f, 1f)))
                    || result[i] != Depth8.FromUnit(to.Blue.FromLinear(Math.Clamp(b, 0f, 1f)))
                )
                {
                    context.Require(false, $"MatrixTable8.Transform: pixel {i / 3} is not what the curves and the matrix give.");
                    return;
                }
            }
        }
    }

    private static void FastTable(CheckContext context)
    {
        Random random = context.Random(2602);
        foreach (int inputs in (int[])[3, 4])
        {
            int points = inputs == 3 ? 33 : 17;
            foreach (int outputs in (int[])[3, 4])
            {
                // One small grid as the pipeline; the table samples it, and so does the interpolation below.
                int[] axes = new int[inputs];
                Array.Fill(axes, 3);
                ushort[] words = new ushort[(int)Math.Pow(3, inputs) * outputs];
                for (int i = 0; i < words.Length; i++)
                    words[i] = (ushort)random.Next(65536);
                var pipeline = new IccPipeline([new IccGrid(axes, outputs, words, trilinear: false)]);
                byte[] source = new byte[inputs * 3000];
                random.NextBytes(source);
                for (int i = 0; i < 40 * inputs; i++)
                    source[i] = random.Next(2) == 0 ? (byte)0 : (byte)255;
                byte[] result = new byte[source.Length / inputs * outputs];
                FastTable8.Build(pipeline).Transform(source, result, source.Length / inputs);

                float[] expected = new float[outputs];
                for (int pixel = 0; pixel < source.Length / inputs; pixel++)
                {
                    Interpolated(pipeline, source.AsSpan(pixel * inputs, inputs), points, expected);
                    for (int i = 0; i < outputs; i++)
                    {
                        float level = expected[i] * 255f;
                        byte got = result[(pixel * outputs) + i];
                        if (Math.Abs(got - level) > 0.501f)
                        {
                            context.Require(
                                false,
                                $"FastTable8.Transform: {inputs} to {outputs}, pixel {pixel}: {got} for {level}"
                            );
                            return;
                        }
                    }
                }
            }
        }
    }

    // The tetrahedron's corners in the order of the axes' rests, the first of four axes linear between two of them.
    private static void Interpolated(IccPipeline pipeline, ReadOnlySpan<byte> pixel, int points, float[] result)
    {
        int first = pixel.Length - 3;
        Span<float> node = stackalloc float[4];
        Span<float> rests = stackalloc float[4];
        for (int i = 0; i < pixel.Length; i++)
        {
            float position = pixel[i] / 255f * (points - 1);
            node[i] = MathF.Floor(position);
            rests[i] = position - node[i];
        }
        int[] order = [first, first + 1, first + 2];
        float[] keys = [rests[first], rests[first + 1], rests[first + 2]];
        Array.Sort(keys, order);

        Span<float> at = stackalloc float[4];
        Span<float> device = stackalloc float[4];
        Span<float> value = stackalloc float[result.Length];
        result.AsSpan().Clear();
        for (int side = 0; side <= first; side++)
        {
            float share =
                first == 0 ? 1f
                : side == 0 ? 1f - rests[0]
                : rests[0];
            node.CopyTo(at);
            if (side == 1)
                at[0]++;
            float previous = 1f;
            for (int corner = 0; corner < 4; corner++)
            {
                float next = corner < 3 ? keys[2 - corner] : 0f;
                for (int i = 0; i < pixel.Length; i++)
                    device[i] = Math.Min(at[i], points - 1) / (points - 1);
                pipeline.Evaluate(device[..pixel.Length], value, 1);
                for (int i = 0; i < result.Length; i++)
                    result[i] += share * (previous - next) * value[i];
                previous = next;
                if (corner < 3)
                    at[order[2 - corner]]++;
            }
        }
    }

    private static void GridTable(CheckContext context)
    {
        Random random = context.Random(2603);
        const int Points = 9;
        ushort[] words = new ushort[Points * Points * Points * 3];
        for (int i = 0; i < words.Length; i++)
            words[i] = (ushort)(random.Next(8) == 0 ? 65535 * random.Next(2) : random.Next(65536));
        ushort[] bent = [0, 9000, 30000, 41000, 65535];
        foreach (
            ushort[][] curves in (ushort[][][])
                [
                    [
                        [0, 65535],
                        [0, 65535],
                        [0, 65535],
                    ],
                    [bent, [0, 65535], bent],
                ]
        )
        {
            var pipeline = new IccPipeline([
                new IccTableCurves(curves),
                new IccGrid([Points, Points, Points], 3, words, trilinear: false),
                new IccTableCurves([curves[2], curves[1], curves[1]]),
                new IccMatrixStage([1.4, -0.3, -0.1, -0.2, 1.3, -0.1, 0.02, -0.1, 1.08], [0.01, -0.02, 0]),
                IccMatrixStage.Scale(0.98),
                new IccToneCurveStage(ToneCurveSet.Srgb, null, toLinear: false),
            ]);
            GridTable16? table = GridTable16.Build(pipeline);
            if (table is null)
            {
                context.Require(false, "GridTable16.Transform: the pipeline has no table.");
                return;
            }

            ushort[] source = new ushort[3 * 20_000];
            random.NextBytes(MemoryMarshal.AsBytes(source.AsSpan()));
            for (int i = 0; i < 600; i++)
                source[i] = (ushort)(
                    random.Next(3) switch
                    {
                        0 => 0,
                        1 => 65535,
                        _ => source[i],
                    }
                );
            ushort[] result = new ushort[source.Length];
            table.Transform(source, 3, [0, 1, 2], result, 3, [0, 1, 2], source.Length / 3);

            float[] units = [.. source.Select(v => v / 65535f)];
            float[] expected = new float[source.Length];
            float[] single = new float[source.Length];
            pipeline.Evaluate(units, expected, units.Length / 3);
            table.Transform(units, single, units.Length / 3);
            for (int i = 0; i < source.Length; i++)
            {
                float level = Math.Clamp(expected[i], 0f, 1f) * 65535f;
                // Half a level of rounding, half of the curve's interpolation, and the joined matrices' single precision.
                if (Math.Abs(result[i] - level) > 1.1f || result[i] != (ushort)MathF.Round(single[i] * 65535f))
                {
                    context.Require(
                        false,
                        $"GridTable16.Transform: sample {i}: {result[i]} and {single[i] * 65535f} for {level}"
                    );
                    return;
                }
            }
        }
    }
}
