using System.Runtime.InteropServices;
using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    private const string CompositingModule = "Imaging/Compositing";
    private const int TileSide = TileFormat.TileSize;

    // The 256-bit bodies consume eight pixels per iteration, the uniform Over two.
    private const int CompositeStep = 8;
    private const int UniformStep = 2;

    private delegate void OverKernel(Span<float> acc, ReadOnlySpan<float> cover, SimdWidth width);

    private static void RegisterCompositing(List<Check> checks)
    {
        checks.Add(new(CompositingModule, "simd CompositeKernels.Quantize", CompositeQuantize));
        checks.Add(new(CompositingModule, "simd PyramidMath.Downsample2x2", PyramidDownsample));
        checks.Add(new(CompositingModule, "simd CompositeKernels.OverNormal8", c => CompositeOverSource(c, wide: false)));
        checks.Add(new(CompositingModule, "simd CompositeKernels.OverNormal16", c => CompositeOverSource(c, wide: true)));
        checks.Add(new(CompositingModule, "simd CompositeKernels.OverNormalUniform", CompositeOverUniform));
        checks.Add(new(CompositingModule, "simd LayerEffectRenderer.AddPair", EffectAddPair));
    }

    private static void EffectAddPair(CheckContext context)
    {
        Random random = context.Random(75);
        for (int length = 0; length <= 34; length++)
            foreach (bool both in new[] { false, true })
            {
                uint weight = (uint)random.Next(65537);
                uint[] sums = SimdHarness.Integers<uint>(random, length);
                ushort[] first = SimdHarness.Integers<ushort>(random, length);
                ushort[] second = SimdHarness.Integers<ushort>(random, length);
                uint[] expected = [.. sums.Select((sum, i) => unchecked(sum + ((first[i] + (both ? second[i] : 0u)) * weight)))];
                LayerEffectRenderer.AddPair(sums, first, both ? second : [], weight);
                context.Require(sums.AsSpan().SequenceEqual(expected), $"LayerEffectRenderer.AddPair: {length} sums differ");
            }
    }

    private static void CompositeQuantize(CheckContext context)
    {
        var random = context.Random(7);
        float[] carried = new float[TileSide * TileSide * 4];
        float[] awkward = [0f, -0f, 1f, -1e-9f, 1.0000001f, 1e-30f, 0.5f, 255f, -3f];
        for (int i = 0; i < carried.Length; i++)
            carried[i] = i % 37 == 0 ? awkward[random.Next(awkward.Length)] : (float)random.NextDouble() * 1.02f;

        foreach (bool is16 in new[] { false, true })
        {
            (byte[] output, bool any) = QuantizeAtEveryWidth(context, carried, is16);
            string label = is16 ? "CompositeKernels.Quantize(16)" : "CompositeKernels.Quantize(8)";
            bool expectedAny = false;
            for (int p = 0; p < TileSide * TileSide; p++)
            {
                if (carried[(p * 4) + 3] > 0f)
                    expectedAny = true;
                for (int channel = 0; channel < 4; channel++)
                {
                    float unit = carried[(p * 4) + (channel == 3 ? 3 : 2 - channel)];
                    int expected = is16 ? Depth16.FromUnit(unit) : Depth8.FromUnit(unit);
                    int actual = is16 ? MemoryMarshal.Cast<byte, ushort>(output)[(p * 4) + channel] : output[(p * 4) + channel];
                    context.Require(
                        expected == actual,
                        $"{label}: Scalar pixel {p} channel {channel} is {actual}, FromUnit {expected}"
                    );
                }
            }
            context.Require(expectedAny == any, $"{label}: Scalar reported {any} for some alpha above zero");
        }

        var sweep = context.Random(71);
        foreach (int length in SimdHarness.Lengths(CompositeStep))
        {
            foreach (bool mixed in new[] { false, true })
            {
                float[] acc = SimdHarness.Floats(sweep, length * 4, mixed);
                QuantizeAtEveryWidth(context, acc, is16: false);
                QuantizeAtEveryWidth(context, acc, is16: true);
            }
        }
        float[] longRun = SimdHarness.Floats(sweep, 10_000 * 4, mixed: true);
        QuantizeAtEveryWidth(context, longRun, is16: false);
        QuantizeAtEveryWidth(context, longRun, is16: true);
    }

    private static (byte[] Output, bool Any) QuantizeAtEveryWidth(CheckContext context, float[] acc, bool is16)
    {
        string label = is16 ? "CompositeKernels.Quantize(16)" : "CompositeKernels.Quantize(8)";
        int count = acc.Length / 4;
        byte[][] results = new byte[3][];
        bool[] flags = new bool[3];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            Guarded<float> source = Guarded<float>.Copy(acc);
            Guarded<byte> destination = Guarded<byte>.Zeroed(count * (is16 ? 8 : 4));
            flags[(int)width] = CompositeKernels.Quantize(source.Body, destination.Body, count, is16, width);
            SimdHarness.Intact(context, label, width, destination);
            SimdHarness.Unchanged(context, label, width, source, acc);
            results[(int)width] = destination.Body.ToArray();
        }

        SimdHarness.Agree<byte>(context, label, SimdWidth.V128, results[0], results[1], NaNRule.BitExact);
        SimdHarness.Agree<byte>(context, label, SimdWidth.V256, results[0], results[2], NaNRule.BitExact);
        context.Require(flags[1] == flags[0], $"{label}: V128 reported {flags[1]} for some alpha above zero, Scalar {flags[0]}");
        context.Require(flags[2] == flags[0], $"{label}: V256 reported {flags[2]} for some alpha above zero, Scalar {flags[0]}");
        return (results[0], flags[0]);
    }

    private static void PyramidDownsample(CheckContext context)
    {
        const string label = "PyramidMath.Downsample2x2";
        byte[] carried = new byte[TileFormat.Bgra8.BytesPerTile];
        context.Random(66).NextBytes(carried);
        byte[] saturated = new byte[TileFormat.Bgra8.BytesPerTile];
        saturated.AsSpan().Fill(255);
        byte[] wide = new byte[TileFormat.Bgra16.BytesPerTile];
        context.Random(68).NextBytes(wide);
        byte[] alpha = new byte[TileFormat.Alpha8.BytesPerTile];
        context.Random(69).NextBytes(alpha);
        (TileFormat Format, byte[] Tile)[] tiles =
        [
            (TileFormat.Bgra8, carried),
            (TileFormat.Bgra8, SimdHarness.Integers<byte>(context.Random(67), TileFormat.Bgra8.BytesPerTile)),
            (TileFormat.Bgra8, saturated),
            (TileFormat.Bgra16, wide),
            (TileFormat.Alpha8, alpha),
        ];

        foreach ((TileFormat format, byte[] tile) in tiles)
        {
            for (int qy = 0; qy < 2; qy++)
            for (int qx = 0; qx < 2; qx++)
            {
                byte[][] results = new byte[3][];
                foreach (SimdWidth width in SimdHarness.Widths)
                {
                    Guarded<byte> source = Guarded<byte>.Copy(tile);
                    Guarded<byte> destination = Guarded<byte>.Zeroed(tile.Length);
                    PyramidMath.Downsample2x2(source.Body, destination.Body, qx, qy, format, width);
                    SimdHarness.Intact(context, label, width, destination);
                    SimdHarness.Unchanged(context, label, width, source, tile);
                    results[(int)width] = destination.Body.ToArray();
                }

                SimdHarness.Agree<byte>(context, label, SimdWidth.V128, results[0], results[1], NaNRule.BitExact);
                SimdHarness.Agree<byte>(context, label, SimdWidth.V256, results[0], results[2], NaNRule.BitExact);
                if (format == TileFormat.Bgra8)
                    BoxAverageOracle(context, label, tile, results[0], qx, qy);
            }
        }
    }

    private static void BoxAverageOracle(CheckContext context, string label, byte[] source, byte[] output, int qx, int qy)
    {
        for (int dy = 0; dy < TileSide / 2; dy++)
        for (int dx = 0; dx < TileSide / 2; dx++)
        for (int c = 0; c < 4; c++)
        {
            int so = ((2 * dy * TileSide) + (2 * dx)) * 4;
            int at = ((((qy * (TileSide / 2)) + dy) * TileSide) + (qx * (TileSide / 2)) + dx) * 4;
            int[] box = [so, so + 4, so + (TileSide * 4), so + ((TileSide + 1) * 4)];
            int alpha = box.Sum(p => source[p + 3]);
            int expected =
                c == 3 || alpha == 0
                    ? (box.Sum(p => source[p + c]) + 2) / 4
                    : (box.Sum(p => source[p + c] * source[p + 3]) + (alpha / 2)) / alpha;
            context.Require(
                expected == output[at + c],
                $"{label}: Scalar q{qx},{qy} d{dx},{dy} ch{c} is {output[at + c]}, the average weighted by alpha {expected}"
            );
        }
    }

    private static void CompositeOverSource(CheckContext context, bool wide)
    {
        string label = wide ? "CompositeKernels.OverNormal16" : "CompositeKernels.OverNormal8";
        float max = wide ? 65535f : 255f;

        var random = context.Random(19);
        byte[] bytes = new byte[TileSide * 4];
        random.NextBytes(bytes);
        ushort[] shorts = new ushort[TileSide * 4];
        for (int i = 0; i < shorts.Length; i++)
            shorts[i] = (ushort)random.Next(65536);

        for (int count = 1; count <= TileSide; count++)
        {
            float[] seed = new float[count * 4];
            float[] cover = new float[count * 4];
            for (int i = 0; i < count; i++)
            {
                float c = (i + count) % 5 == 0 ? 1f : (float)random.NextDouble();
                for (int ch = 0; ch < 4; ch++)
                {
                    seed[(i * 4) + ch] = count % 2 == 0 ? 0f : (float)random.NextDouble();
                    cover[(i * 4) + ch] = c;
                }
            }

            float[] scalar = OverAtEveryWidth(
                context,
                label,
                seed,
                cover,
                NaNRule.BitExact,
                SourceKernel(context, label, wide, bytes, shorts, count)
            );
            float[] expected = (float[])seed.Clone();
            for (int i = 0; i < count; i++)
            {
                int o = i * 4;
                float Channel(int k) => wide ? shorts[o + k] / max : bytes[o + k] / max;
                OverPixelOracle(expected, o, Channel(2), Channel(1), Channel(0), Channel(3), cover[o]);
            }
            OracleAgrees(context, label, expected, scalar);
        }

        var sweep = context.Random(wide ? 191 : 190);
        foreach (int length in SimdHarness.Lengths(CompositeStep))
        {
            foreach (bool mixed in new[] { false, true })
                SweepOverSource(context, label, wide, sweep, length, mixed);
        }
        SweepOverSource(context, label, wide, sweep, 10_000, mixed: true);
    }

    private static void SweepOverSource(CheckContext context, string label, bool wide, Random random, int count, bool mixed)
    {
        float[] seed = SimdHarness.Floats(random, count * 4, mixed);
        float[] cover = PerPixel(SimdHarness.Floats(random, count, mixed));
        byte[] bytes = wide ? [] : SimdHarness.Integers<byte>(random, count * 4);
        ushort[] shorts = wide ? SimdHarness.Integers<ushort>(random, count * 4) : [];
        NaNRule rule = SimdHarness.RuleFor([.. seed, .. cover], moveOrSelect: false);
        OverAtEveryWidth(context, label, seed, cover, rule, SourceKernel(context, label, wide, bytes, shorts, count));
    }

    private static OverKernel SourceKernel(
        CheckContext context,
        string label,
        bool wide,
        byte[] bytes,
        ushort[] shorts,
        int count
    ) =>
        (acc, cover, width) =>
        {
            if (wide)
            {
                Guarded<ushort> source = Guarded<ushort>.Copy(shorts);
                CompositeKernels.OverNormal16(acc, source.Body, cover, count, width);
                SimdHarness.Unchanged(context, label, width, source, shorts);
            }
            else
            {
                Guarded<byte> source = Guarded<byte>.Copy(bytes);
                CompositeKernels.OverNormal8(acc, source.Body, cover, count, width);
                SimdHarness.Unchanged(context, label, width, source, bytes);
            }
        };

    private static void CompositeOverUniform(CheckContext context)
    {
        const string label = "CompositeKernels.OverNormalUniform";
        var random = context.Random(101);
        // Alpha and cover reach exactly 0 and exactly 1 often: those are OverPixel's branch edges.
        float Sample() =>
            random.Next(6) switch
            {
                0 => 0f,
                1 => 1f,
                _ => (float)random.NextDouble(),
            };

        for (int trial = 0; trial < 60; trial++)
        {
            int count = 1 + random.Next(TileSide);
            float[] seed = new float[count * 4];
            float[] colour = new float[count * 4];
            float[] cover = new float[count * 4];
            // Trials 0-19 start from a transparent accumulator, the case the vector Over shortcuts.
            bool clearBackdrop = trial < 20;
            for (int i = 0; i < count; i++)
            {
                float c = Sample();
                for (int ch = 0; ch < 4; ch++)
                {
                    seed[(i * 4) + ch] =
                        clearBackdrop ? 0f
                        : ch == 3 ? Sample()
                        : (float)random.NextDouble();
                    colour[(i * 4) + ch] = ch == 3 ? Sample() : (float)random.NextDouble();
                    cover[(i * 4) + ch] = c;
                }
            }

            float[] scalar = OverAtEveryWidth(context, label, seed, cover, NaNRule.BitExact, UniformKernel(colour, count));
            float[] expected = (float[])seed.Clone();
            for (int o = 0; o < count * 4; o += 4)
                OverPixelOracle(expected, o, colour[0], colour[1], colour[2], colour[3], cover[o]);
            OracleAgrees(context, label, expected, scalar);
        }

        var sweep = context.Random(1010);
        foreach (int length in SimdHarness.Lengths(UniformStep))
        {
            foreach (bool mixed in new[] { false, true })
                SweepOverUniform(context, label, sweep, length, mixed);
        }
        SweepOverUniform(context, label, sweep, 10_000, mixed: true);
    }

    private static void SweepOverUniform(CheckContext context, string label, Random random, int count, bool mixed)
    {
        float[] seed = SimdHarness.Floats(random, count * 4, mixed);
        float[] cover = PerPixel(SimdHarness.Floats(random, count, mixed));
        float[] colour = SimdHarness.Floats(random, 16, mixed)[..4];
        NaNRule rule = SimdHarness.RuleFor([.. seed, .. cover, .. colour], moveOrSelect: false);
        OverAtEveryWidth(context, label, seed, cover, rule, UniformKernel(colour, count));
    }

    private static OverKernel UniformKernel(float[] colour, int count) =>
        (acc, cover, width) =>
            CompositeKernels.OverNormalUniform(acc, colour[0], colour[1], colour[2], colour[3], cover, count, width);

    private static float[] OverAtEveryWidth(
        CheckContext context,
        string label,
        float[] seed,
        float[] cover,
        NaNRule rule,
        OverKernel kernel
    )
    {
        float[][] results = new float[3][];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            Guarded<float> acc = Guarded<float>.Copy(seed);
            Guarded<float> coverage = Guarded<float>.Copy(cover);
            kernel(acc.Body, coverage.Body, width);
            SimdHarness.Intact(context, label, width, acc);
            SimdHarness.Unchanged(context, label, width, coverage, cover);
            results[(int)width] = acc.Body.ToArray();
        }

        SimdHarness.Agree<float>(context, label, SimdWidth.V128, results[0], results[1], rule);
        SimdHarness.Agree<float>(context, label, SimdWidth.V256, results[0], results[2], rule);
        return results[0];
    }

    // The kernels take each pixel's coverage replicated across its four lanes.
    private static float[] PerPixel(float[] values)
    {
        float[] lanes = new float[values.Length * 4];
        for (int i = 0; i < lanes.Length; i++)
            lanes[i] = values[i / 4];
        return lanes;
    }

    private static void OverPixelOracle(float[] acc, int o, float sr, float sg, float sb, float sa, float cover) =>
        BlendMath.OverPixel(
            BlendMode.Normal,
            acc[o],
            acc[o + 1],
            acc[o + 2],
            acc[o + 3],
            sr,
            sg,
            sb,
            sa,
            cover,
            out acc[o],
            out acc[o + 1],
            out acc[o + 2],
            out acc[o + 3]
        );

    private static void OracleAgrees(CheckContext context, string label, float[] expected, float[] actual)
    {
        for (int i = 0; i < expected.Length; i++)
        {
            uint e = BitConverter.SingleToUInt32Bits(expected[i]);
            uint a = BitConverter.SingleToUInt32Bits(actual[i]);
            context.Require(e == a, $"{label}: Scalar differs from BlendMath.OverPixel at element {i}: 0x{e:X8} / 0x{a:X8}");
        }
    }
}
