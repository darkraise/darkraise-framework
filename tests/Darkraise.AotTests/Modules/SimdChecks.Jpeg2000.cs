using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The JPEG 2000 wavelets and component transforms: every width must give the scalar bits and keep to its rows, on rows of
// every length up to two 256-bit steps past a tail.
internal static partial class SimdChecks
{
    private const string Jpeg2000Module = "Imaging/Codecs/Jpeg2000";

    private static readonly CodestreamComponent[] Jpeg2000Components =
    [
        new(1, 1, 8, false),
        new(1, 1, 8, true),
        new(1, 1, 16, false),
        new(1, 1, 31, true),
    ];

    private static void RegisterJpeg2000(List<Check> checks)
    {
        checks.Add(new(Jpeg2000Module, "simd WaveletKernels.Lift", WaveletLift));
        checks.Add(new(Jpeg2000Module, "simd WaveletKernels.Scale", WaveletScale));
        checks.Add(new(Jpeg2000Module, "simd WaveletKernels.Interleave", WaveletInterleave));
        checks.Add(new(Jpeg2000Module, "simd WaveletKernels.Deinterleave", WaveletDeinterleave));
        checks.Add(new(Jpeg2000Module, "simd ComponentTransform.InverseReversible", InverseReversible));
        checks.Add(new(Jpeg2000Module, "simd ComponentTransform.InverseIrreversible", InverseIrreversible));
        checks.Add(new(Jpeg2000Module, "simd ComponentTransform.ForwardReversible", ForwardReversible));
        checks.Add(new(Jpeg2000Module, "simd ComponentTransform.ForwardIrreversible", ForwardIrreversible));
        checks.Add(new(Jpeg2000Module, "simd ComponentTransform.ShiftToSamples", ShiftToSamples));
        checks.Add(new(Jpeg2000Module, "simd ComponentTransform.RoundToSamples", RoundToSamples));
        checks.Add(new(Jpeg2000Module, "simd ComponentTransform.ShiftFromSamples", ShiftFromSamples));
    }

    // Runs a kernel on guarded copies of the rows at each width; every row is compared afterwards, the written ones and
    // those only read.
    private static void Jpeg2000Widths<T>(CheckContext context, string label, T[][] rows, Action<SimdWidth, Guarded<T>[]> run)
        where T : unmanaged
    {
        T[][]? scalar = null;
        foreach (SimdWidth width in (SimdWidth[])[SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256])
        {
            Guarded<T>[] buffers = [.. rows.Select(row => Guarded<T>.Copy(row))];
            run(width, buffers);
            foreach (Guarded<T> buffer in buffers)
                SimdHarness.Intact(context, label, width, buffer);
            T[][] results = [.. buffers.Select(buffer => buffer.Body.ToArray())];
            scalar ??= results;
            for (int row = 0; row < rows.Length; row++)
                SimdHarness.Agree<T>(context, label, width, scalar[row], results[row], NaNRule.BitExact);
        }
    }

    // Coefficients of a deep picture; every fourth row spans the whole range, where sums wrap.
    private static int[] Jpeg2000Integers(Random random, int length, int trial)
    {
        int range = trial % 4 == 3 ? int.MaxValue : 1 << 20;
        return [.. Enumerable.Range(0, length).Select(_ => random.Next(-range, range))];
    }

    private static void WaveletLift(CheckContext context)
    {
        var random = new Random(4201);
        for (int trial = 0; trial < 96; trial++)
        {
            int n = 1 + (trial % 24);
            int[][] rows = [.. Enumerable.Range(0, 4).Select(_ => Jpeg2000Integers(random, n, trial))];
            foreach (LiftingStep step in Enum.GetValues<LiftingStep>())
            {
                Jpeg2000Widths(
                    context,
                    $"WaveletKernels.Lift {step}",
                    rows,
                    (width, r) => WaveletKernels.Lift(r[0].Body, r[1].Body, r[2].Body, r[3].Body, step, width)
                );
            }
            float[][] floats = [.. Enumerable.Range(0, 4).Select(_ => Floats(random, n, -5000, 5000))];
            float factor = (float)(random.NextDouble() * 4) - 2;
            Jpeg2000Widths(
                context,
                "WaveletKernels.Lift",
                floats,
                (width, r) => WaveletKernels.Lift(r[0].Body, r[1].Body, r[2].Body, r[3].Body, factor, width)
            );
        }
    }

    private static void WaveletScale(CheckContext context)
    {
        var random = new Random(4202);
        for (int n = 1; n < 48; n++)
        {
            Jpeg2000Widths(
                context,
                "WaveletKernels.Scale",
                [Floats(random, n, 0, 1), Floats(random, n, -5000, 5000)],
                (width, r) => WaveletKernels.Scale(r[0].Body, r[1].Body, 1.230174105f, width)
            );
        }
    }

    private static uint[] Jpeg2000Words(Random random, int length) =>
        [.. Enumerable.Range(0, length).Select(_ => (uint)random.NextInt64(1L << 32))];

    private static void WaveletInterleave(CheckContext context)
    {
        var random = new Random(4203);
        for (int n = 1; n < 72; n++)
        {
            Jpeg2000Widths(
                context,
                "WaveletKernels.Interleave",
                [Jpeg2000Words(random, (n + 1) / 2), Jpeg2000Words(random, n / 2), new uint[n]],
                (width, r) => WaveletKernels.Interleave(r[0].Body, r[1].Body, r[2].Body, width)
            );
        }
    }

    private static void WaveletDeinterleave(CheckContext context)
    {
        var random = new Random(4204);
        for (int n = 1; n < 72; n++)
        {
            Jpeg2000Widths(
                context,
                "WaveletKernels.Deinterleave",
                [Jpeg2000Words(random, n), new uint[(n + 1) / 2], new uint[n / 2]],
                (width, r) => WaveletKernels.Deinterleave(r[0].Body, r[1].Body, r[2].Body, width)
            );
        }
    }

    private static void InverseReversible(CheckContext context) =>
        Jpeg2000Triples(
            context,
            "ComponentTransform.InverseReversible",
            4205,
            Jpeg2000Integers,
            (width, r) => ComponentTransform.InverseReversible(r[0].Body, r[1].Body, r[2].Body, width)
        );

    private static void InverseIrreversible(CheckContext context) =>
        Jpeg2000Triples(
            context,
            "ComponentTransform.InverseIrreversible",
            4206,
            (random, n, _) => Floats(random, n, -70000, 70000),
            (width, r) => ComponentTransform.InverseIrreversible(r[0].Body, r[1].Body, r[2].Body, width)
        );

    private static void ForwardReversible(CheckContext context) =>
        Jpeg2000Triples(
            context,
            "ComponentTransform.ForwardReversible",
            4207,
            Jpeg2000Integers,
            (width, r) => ComponentTransform.ForwardReversible(r[0].Body, r[1].Body, r[2].Body, width)
        );

    private static void ForwardIrreversible(CheckContext context) =>
        Jpeg2000Triples(
            context,
            "ComponentTransform.ForwardIrreversible",
            4208,
            (random, n, _) => Floats(random, n, -70000, 70000),
            (width, r) => ComponentTransform.ForwardIrreversible(r[0].Body, r[1].Body, r[2].Body, width)
        );

    private static void Jpeg2000Triples<T>(
        CheckContext context,
        string label,
        int seed,
        Func<Random, int, int, T[]> row,
        Action<SimdWidth, Guarded<T>[]> run
    )
        where T : unmanaged
    {
        var random = new Random(seed);
        for (int trial = 0; trial < 96; trial++)
        {
            int n = 1 + (trial % 24);
            Jpeg2000Widths(context, label, [row(random, n, trial), row(random, n, trial), row(random, n, trial)], run);
        }
    }

    private static void ShiftToSamples(CheckContext context)
    {
        var random = new Random(4209);
        for (int trial = 0; trial < 96; trial++)
        {
            CodestreamComponent component = Jpeg2000Components[trial / 24];
            Jpeg2000Widths(
                context,
                $"ComponentTransform.ShiftToSamples {component}",
                [Jpeg2000Integers(random, 1 + (trial % 24), trial)],
                (width, r) => ComponentTransform.ShiftToSamples(r[0].Body, component, width)
            );
        }
    }

    // Halves, which round to even, beside values past the range of the component and of an int.
    private static void RoundToSamples(CheckContext context)
    {
        var random = new Random(4210);
        for (int trial = 0; trial < 96; trial++)
        {
            CodestreamComponent component = Jpeg2000Components[trial / 24];
            int n = 1 + (trial % 24);
            float[] coefficients = Floats(random, n, -400, 400);
            for (int i = trial % 3; i < n; i += 3)
                coefficients[i] = i % 2 == 0 ? MathF.Floor(coefficients[i]) + 0.5f : coefficients[i] * 1e8f;
            Jpeg2000Widths(
                context,
                $"ComponentTransform.RoundToSamples {component}",
                [new int[n]],
                (width, r) => ComponentTransform.RoundToSamples(coefficients, r[0].Body, component, width)
            );
        }
    }

    private static void ShiftFromSamples(CheckContext context)
    {
        var random = new Random(4211);
        for (int trial = 0; trial < 96; trial++)
        {
            CodestreamComponent component = Jpeg2000Components[trial / 24];
            Jpeg2000Widths(
                context,
                $"ComponentTransform.ShiftFromSamples {component}",
                [Jpeg2000Integers(random, 1 + (trial % 24), trial)],
                (width, r) => ComponentTransform.ShiftFromSamples(r[0].Body, component, width)
            );
        }
    }
}
