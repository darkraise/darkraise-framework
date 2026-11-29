using System.Runtime.Intrinsics;
using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    private const string ColorRowsModule = "Imaging/Develop/Pipeline";

    // Signed zeros, NaNs with two payloads and both signs, infinities, and ordinary values: every case
    // where Math.Max, Math.Min and Math.Clamp are defined by more than an ordinary comparison.
    internal static readonly float[] Specials =
    [
        0f,
        -0f,
        1f,
        -1f,
        0.5f,
        -0.5f,
        2f,
        float.Epsilon,
        -float.Epsilon,
        1e-6f,
        1e-7f,
        float.PositiveInfinity,
        float.NegativeInfinity,
        float.NaN,
        BitConverter.Int32BitsToSingle(0x7FC00001),
        BitConverter.Int32BitsToSingle(unchecked((int)0xFFC00002)),
    ];

    private static void RegisterColorRows(List<Check> checks)
    {
        checks.Add(new(ColorRowsModule, "simd ColorRows.Clamp", RowsClamp));
        checks.Add(new(ColorRowsModule, "simd ColorRows.Gather", RowsGather));
        checks.Add(new(ColorRowsModule, "simd ColorRows.SampleUnitLut", RowsSampleUnitLut));
        checks.Add(new(ColorRowsModule, "simd ColorRows.PerLane", RowsPerLane));
        checks.Add(new(ColorRowsModule, "simd ColorRows.Decode", c => RowsTransfer(c, decode: true)));
        checks.Add(new(ColorRowsModule, "simd ColorRows.Encode", c => RowsTransfer(c, decode: false)));
        checks.Add(new(ColorRowsModule, "simd ColorRows.Max", c => RowsMaxMin(c, max: true)));
        checks.Add(new(ColorRowsModule, "simd ColorRows.Min", c => RowsMaxMin(c, max: false)));
        checks.Add(new("Imaging/Color", "simd Matrix3.Apply", MatrixApply));
    }

    private static void RowsClamp(CheckContext context)
    {
        const string label = "ColorRows.Clamp";
        var zero128 = Vector128<float>.Zero;
        var one128 = Vector128.Create(1f);
        var zero256 = Vector256<float>.Zero;
        var one256 = Vector256.Create(1f);
        foreach (float[] inputs in RowInputs(context, 21, Specials))
        {
            Unary(
                context,
                label,
                inputs,
                v => Math.Clamp(v, 0f, 1f),
                v => ColorRows.Clamp(v, zero128, one128),
                v => ColorRows.Clamp(v, zero256, one256),
                moveOrSelect: true
            );
        }
    }

    private static void RowsPerLane(CheckContext context)
    {
        foreach (float[] inputs in RowInputs(context, 22, Specials))
        {
            Unary(
                context,
                "ColorRows.PerLane(Sqrt)",
                inputs,
                MathF.Sqrt,
                v => ColorRows.PerLane(v, MathF.Sqrt),
                v => ColorRows.PerLane(v, MathF.Sqrt),
                moveOrSelect: false
            );
        }
    }

    private static void RowsSampleUnitLut(CheckContext context)
    {
        foreach (int size in new[] { 1024, 17 })
        {
            var random = context.Random(size);
            float[] lut = new float[size];
            for (int k = 0; k < size; k++)
                lut[k] = (float)random.NextDouble();
            List<float> carried = [];
            for (int k = 0; k < size; k++)
            {
                float v = k / (float)(size - 1);
                carried.AddRange([v, MathF.BitDecrement(v), MathF.BitIncrement(v)]);
            }
            carried.AddRange(Specials);
            for (int k = 0; k < 2000; k++)
                carried.Add((float)(random.NextDouble() * 1.6 - 0.3));

            foreach (float[] inputs in RowInputs(context, 23 + size, [.. carried]))
            {
                Unary(
                    context,
                    $"ColorRows.SampleUnitLut({size})",
                    inputs,
                    v => CompiledDevelopPlan.SampleUnitLut(lut, v),
                    v => ColorRows.SampleUnitLut(lut, v),
                    v => ColorRows.SampleUnitLut(lut, v),
                    moveOrSelect: false
                );
            }
        }
    }

    private static void RowsTransfer(CheckContext context, bool decode)
    {
        string label = decode ? "ColorRows.Decode" : "ColorRows.Encode";
        int tableSize = decode ? SrgbTransfer.DecodeSize : SrgbTransfer.EncodeSize;
        Func<float, float> scalar = decode ? SrgbTransfer.Decode : SrgbTransfer.Encode;
        Func<Vector128<float>, Vector128<float>> v128 = decode ? ColorRows.Decode : ColorRows.Encode;
        Func<Vector256<float>, Vector256<float>> v256 = decode ? ColorRows.Decode : ColorRows.Encode;

        foreach (float[] inputs in RowInputs(context, decode ? 38 : 39, TransferInputs(context, tableSize)))
            Unary(context, label, inputs, scalar, v128, v256, moveOrSelect: false);

        // Lanes at or above 1 take the exact curve, beside lanes that take the table.
        Func<float, float> exact = decode ? Srgb.Decode : Srgb.Encode;
        float[] lanes = [0.5f, 1f, 1.5f, -0.25f, 3f, 0.001f, 1f, MathF.BitIncrement(1f)];
        float[][] results = Unary(context, label + " (lanes at or above 1)", lanes, scalar, v128, v256, moveOrSelect: false);
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            for (int k = 0; k < lanes.Length; k++)
            {
                if (lanes[k] < 1f)
                    continue;
                int expected = BitConverter.SingleToInt32Bits(exact(lanes[k]));
                int actual = BitConverter.SingleToInt32Bits(results[(int)width][k]);
                context.Require(expected == actual, $"{label}: {width} lane {k} ({lanes[k]}) is not the exact curve");
            }
        }
    }

    private static float[] TransferInputs(CheckContext context, int tableSize)
    {
        List<float> values = [];
        for (int c = 0; c <= 65535; c++)
            values.Add(c / 65535f);
        for (int c = 0; c <= 255; c++)
            values.Add(c / 255f);
        for (int k = 0; k <= tableSize; k++)
        {
            float v = k / (float)tableSize;
            values.AddRange([v, MathF.BitDecrement(v), MathF.BitIncrement(v)]);
        }
        values.AddRange(Specials);
        var random = context.Random(38);
        for (int k = 0; k < 4000; k++)
            values.Add((float)(random.NextDouble() * 1.6 - 0.3));
        return [.. values];
    }

    private static void RowsGather(CheckContext context)
    {
        const string label = "ColorRows.Gather";
        float[] table = new float[100];
        for (int k = 0; k < table.Length; k++)
            table[k] = k * 0.5f + 0.25f;

        List<int[]> rows =
        [
            [0, 99, 5, 17, 42, 1, 98, 63],
        ];
        foreach (int length in SimdHarness.Lengths(ColorRows.Lanes))
            rows.Add(Indices(context.Random(300 + length), length, table.Length));
        rows.Add(Indices(context.Random(299), 10_000, table.Length));

        foreach (int[] row in rows)
        {
            float[][] results = new float[3][];
            foreach (SimdWidth width in SimdHarness.Widths)
            {
                Guarded<int> source = Guarded<int>.Copy(row);
                Guarded<float> destination = Guarded<float>.Zeroed(row.Length);
                Span<int> at = source.Body;
                Span<float> output = destination.Body;
                int i = 0;
                if (width == SimdWidth.V256)
                {
                    for (; i + ColorRows.Lanes <= row.Length; i += ColorRows.Lanes)
                        ColorRows.Store(ColorRows.Gather(table, Vector256.Create((ReadOnlySpan<int>)at.Slice(i, 8))), output, i);
                }
                else if (width == SimdWidth.V128)
                {
                    for (; i + ColorRows.Lanes128 <= row.Length; i += ColorRows.Lanes128)
                        ColorRows.Store(ColorRows.Gather(table, Vector128.Create((ReadOnlySpan<int>)at.Slice(i, 4))), output, i);
                }
                for (; i < row.Length; i++)
                    output[i] = table[at[i]];

                SimdHarness.Intact(context, label, width, destination);
                SimdHarness.Unchanged(context, label, width, source, row);
                results[(int)width] = destination.Body.ToArray();
            }

            SimdHarness.Agree<float>(context, label, SimdWidth.V128, results[0], results[1], NaNRule.BitExact);
            SimdHarness.Agree<float>(context, label, SimdWidth.V256, results[0], results[2], NaNRule.BitExact);
        }
    }

    private static int[] Indices(Random random, int count, int size)
    {
        int[] indices = new int[count];
        for (int k = 0; k < count; k++)
            indices[k] = random.Next(size);
        return indices;
    }

    private static void RowsMaxMin(CheckContext context, bool max)
    {
        string label = max ? "ColorRows.Max" : "ColorRows.Min";
        Func<float, float, float> scalar = max ? ColorRows.MaxScalar : ColorRows.MinScalar;
        Func<Vector128<float>, Vector128<float>, Vector128<float>> v128 = max ? ColorRows.Max : ColorRows.Min;
        Func<Vector256<float>, Vector256<float>, Vector256<float>> v256 = max ? ColorRows.Max : ColorRows.Min;

        List<(float[] X, float[] Y)> pairs =
        [
            ([.. Specials.SelectMany(x => Specials.Select(_ => x))], [.. Specials.SelectMany(_ => Specials)]),
        ];
        var random = context.Random(max ? 31 : 32);
        foreach (int length in SimdHarness.Lengths(ColorRows.Lanes))
        {
            foreach (bool mixed in new[] { false, true })
                pairs.Add((SimdHarness.Floats(random, length, mixed), SimdHarness.Floats(random, length, mixed)));
        }
        pairs.Add((SimdHarness.Floats(random, 10_000, mixed: true), SimdHarness.Floats(random, 10_000, mixed: true)));

        foreach ((float[] xs, float[] ys) in pairs)
        {
            float[][] results = new float[3][];
            foreach (SimdWidth width in SimdHarness.Widths)
            {
                Guarded<float> x = Guarded<float>.Copy(xs);
                Guarded<float> y = Guarded<float>.Copy(ys);
                Guarded<float> destination = Guarded<float>.Zeroed(xs.Length);
                Span<float> output = destination.Body;
                int i = 0;
                if (width == SimdWidth.V256)
                {
                    for (; i + ColorRows.Lanes <= xs.Length; i += ColorRows.Lanes)
                        ColorRows.Store(v256(ColorRows.Load(x.Body, i), ColorRows.Load(y.Body, i)), output, i);
                }
                else if (width == SimdWidth.V128)
                {
                    for (; i + ColorRows.Lanes128 <= xs.Length; i += ColorRows.Lanes128)
                        ColorRows.Store(v128(ColorRows.Load128(x.Body, i), ColorRows.Load128(y.Body, i)), output, i);
                }
                for (; i < xs.Length; i++)
                    output[i] = scalar(x.Body[i], y.Body[i]);

                SimdHarness.Intact(context, label, width, destination);
                SimdHarness.Unchanged(context, label, width, x, xs);
                SimdHarness.Unchanged(context, label, width, y, ys);
                results[(int)width] = destination.Body.ToArray();
            }

            SimdHarness.Agree<float>(context, label, SimdWidth.V128, results[0], results[1], NaNRule.BitExact);
            SimdHarness.Agree<float>(context, label, SimdWidth.V256, results[0], results[2], NaNRule.BitExact);
        }
    }

    private static void MatrixApply(CheckContext context)
    {
        const string label = "Matrix3.Apply";
        var m = Matrix3.SRgbToXyz.Inverse().Multiply(Matrix3.ProPhotoToXyz);
        var random = context.Random(6);
        List<float> carried = [.. Specials];
        for (int k = 0; k < 2000; k++)
            carried.Add((float)(random.NextDouble() * 2.4 - 0.7));

        foreach (float[] xs in RowInputs(context, 61, [.. carried]))
        {
            float[] ys = new float[xs.Length];
            float[] zs = new float[xs.Length];
            for (int i = 0; i < xs.Length; i++)
            {
                ys[i] = xs[(i * 7 + 3) % xs.Length];
                zs[i] = xs[(i * 13 + 5) % xs.Length];
            }

            float[][][] results = new float[3][][];
            foreach (SimdWidth width in SimdHarness.Widths)
            {
                Guarded<float> x = Guarded<float>.Copy(xs);
                Guarded<float> y = Guarded<float>.Copy(ys);
                Guarded<float> z = Guarded<float>.Copy(zs);
                Guarded<float>[] outputs = [.. Enumerable.Range(0, 3).Select(_ => Guarded<float>.Zeroed(xs.Length))];
                Span<float> ox = outputs[0].Body;
                Span<float> oy = outputs[1].Body;
                Span<float> oz = outputs[2].Body;
                int i = 0;
                if (width == SimdWidth.V256)
                {
                    for (; i + ColorRows.Lanes <= xs.Length; i += ColorRows.Lanes)
                    {
                        m.Apply(
                            ColorRows.Load(x.Body, i),
                            ColorRows.Load(y.Body, i),
                            ColorRows.Load(z.Body, i),
                            out var a,
                            out var b,
                            out var c
                        );
                        ColorRows.Store(a, ox, i);
                        ColorRows.Store(b, oy, i);
                        ColorRows.Store(c, oz, i);
                    }
                }
                else if (width == SimdWidth.V128)
                {
                    for (; i + ColorRows.Lanes128 <= xs.Length; i += ColorRows.Lanes128)
                    {
                        m.Apply(
                            ColorRows.Load128(x.Body, i),
                            ColorRows.Load128(y.Body, i),
                            ColorRows.Load128(z.Body, i),
                            out var a,
                            out var b,
                            out var c
                        );
                        ColorRows.Store(a, ox, i);
                        ColorRows.Store(b, oy, i);
                        ColorRows.Store(c, oz, i);
                    }
                }
                for (; i < xs.Length; i++)
                    m.Apply(x.Body[i], y.Body[i], z.Body[i], out ox[i], out oy[i], out oz[i]);

                foreach (Guarded<float> output in outputs)
                    SimdHarness.Intact(context, label, width, output);
                SimdHarness.Unchanged(context, label, width, x, xs);
                SimdHarness.Unchanged(context, label, width, y, ys);
                SimdHarness.Unchanged(context, label, width, z, zs);
                results[(int)width] = [.. outputs.Select(o => o.Body.ToArray())];
            }

            NaNRule rule = SimdHarness.RuleFor(xs, moveOrSelect: false);
            for (int axis = 0; axis < 3; axis++)
            {
                SimdHarness.Agree<float>(context, label, SimdWidth.V128, results[0][axis], results[1][axis], rule);
                SimdHarness.Agree<float>(context, label, SimdWidth.V256, results[0][axis], results[2][axis], rule);
            }
        }
    }

    // The carried inputs, then every length of one loop step's sweep with and without the special values, then
    // one long seeded run.
    private static IEnumerable<float[]> RowInputs(CheckContext context, int seed, float[] carried)
    {
        yield return carried;
        var random = context.Random(seed);
        foreach (int length in SimdHarness.Lengths(ColorRows.Lanes))
        {
            yield return SimdHarness.Floats(random, length, mixed: false);
            yield return SimdHarness.Floats(random, length, mixed: true);
        }
        yield return SimdHarness.Floats(random, 10_000, mixed: true);
    }

    private static float[][] Unary(
        CheckContext context,
        string label,
        float[] inputs,
        Func<float, float> scalar,
        Func<Vector128<float>, Vector128<float>> v128,
        Func<Vector256<float>, Vector256<float>> v256,
        bool moveOrSelect
    )
    {
        float[][] results = new float[3][];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            Guarded<float> source = Guarded<float>.Copy(inputs);
            Guarded<float> destination = Guarded<float>.Zeroed(inputs.Length);
            Span<float> output = destination.Body;
            int i = 0;
            if (width == SimdWidth.V256)
            {
                for (; i + ColorRows.Lanes <= inputs.Length; i += ColorRows.Lanes)
                    ColorRows.Store(v256(ColorRows.Load(source.Body, i)), output, i);
            }
            else if (width == SimdWidth.V128)
            {
                for (; i + ColorRows.Lanes128 <= inputs.Length; i += ColorRows.Lanes128)
                    ColorRows.Store(v128(ColorRows.Load128(source.Body, i)), output, i);
            }
            for (; i < inputs.Length; i++)
                output[i] = scalar(source.Body[i]);

            SimdHarness.Intact(context, label, width, destination);
            SimdHarness.Unchanged(context, label, width, source, inputs);
            results[(int)width] = destination.Body.ToArray();
        }

        NaNRule rule = SimdHarness.RuleFor(inputs, moveOrSelect);
        SimdHarness.Agree<float>(context, label, SimdWidth.V128, results[0], results[1], rule);
        SimdHarness.Agree<float>(context, label, SimdWidth.V256, results[0], results[2], rule);
        return results;
    }
}
