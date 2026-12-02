using System.Collections.Immutable;
using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    private const string DevelopRowsModule = "Imaging/Develop/Pipeline";

    private static readonly int[] DevelopLengths = [1, 7, 8, 9, 64, 67, 300];
    private static readonly string[] FrontPlanNames = ["rendered", "white-balanced", "exact", "raw"];
    private static readonly string[] BackPlanNames = ["rendered", "presence", "tone", "exact", "raw"];

    internal static readonly DevelopParameters DevelopLit = DevelopParameters.Defaults with
    {
        Tone = DevelopParameters.Defaults.Tone with { ExposureEv = 0.4 },
    };

    internal static readonly float[] DevelopEdges =
    [
        0f,
        -0f,
        1f,
        -1f,
        0.5f,
        1.5f,
        3f,
        -0.25f,
        1e-6f,
        0.04045f,
        0.0031308f,
        1f / 1024f,
        1023f / 1024f,
        1f / 16384f,
        MathF.BitDecrement(1f),
        MathF.BitIncrement(1f),
        float.NaN,
        float.PositiveInfinity,
        float.NegativeInfinity,
    ];

    private delegate void RowKernel(Span<float> r, Span<float> g, Span<float> b, ReadOnlySpan<float> mask, SimdWidth width);

    private static void RegisterDevelopRows(List<Check> checks)
    {
        checks.Add(new(DevelopRowsModule, "simd CompiledDevelopPlan.FrontRow", DevelopFrontRow));
        checks.Add(new(DevelopRowsModule, "simd CompiledDevelopPlan.BackRow", DevelopBackRow));
    }

    private static RawCameraColor SonyCamera() =>
        new(
            [2456f, 1024f, 2264f, 1024f],
            [2.6526406f, 0.93576473f, 1.4023277f, 0f],
            [
                1.5278927f,
                -0.30220068f,
                -0.22569208f,
                0f,
                -0.19239253f,
                1.6219244f,
                -0.42953187f,
                0f,
                0.014407469f,
                -0.42256084f,
                1.4081534f,
                0f,
            ],
            "Sony",
            "ILCE-6400"
        );

    internal static CompiledDevelopPlan DevelopPlan(string name, PixelDepth depth = PixelDepth.Unorm8) =>
        name switch
        {
            "rendered" => CompiledDevelopPlan.Compile(DevelopLit, depth, Matrix3.SRgbToXyz),
            "white-balanced" => CompiledDevelopPlan.Compile(
                DevelopLit with
                {
                    WhiteBalance = new WhiteBalanceSettings
                    {
                        Mode = WhiteBalanceMode.Custom,
                        TemperatureK = 4300,
                        Tint = 12,
                    },
                },
                depth,
                Matrix3.SRgbToXyz
            ),
            "exact" => CompiledDevelopPlan.Compile(DevelopLit, depth, Matrix3.SRgbToXyz, exactTransfer: true),
            "raw" => CompiledDevelopPlan.Compile(
                DevelopLit,
                depth,
                Matrix3.SRgbToXyz,
                camera: new EmbeddedCameraColor(SonyCamera())
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such plan"),
        };

    private static DevelopParameters Vignetted(double amount, double highlights) =>
        DevelopLit with
        {
            Effects = new EffectsSettings
            {
                Vignette = new VignetteSettings { Amount = amount, Highlights = highlights },
            },
        };

    internal static CompiledDevelopPlan DevelopBackPlan(string name, PixelDepth depth = PixelDepth.Unorm8) =>
        name switch
        {
            "presence" => CompiledDevelopPlan.Compile(
                DevelopLit with
                {
                    Presence = new PresenceSettings { Vibrance = 30, Saturation = -20 },
                },
                depth,
                Matrix3.SRgbToXyz
            ),
            "tone" => CompiledDevelopPlan.Compile(
                DevelopLit with
                {
                    Tone = DevelopLit.Tone with { Contrast = 30, Highlights = -40, Shadows = 35, Whites = 20, Blacks = -15 },
                },
                depth,
                Matrix3.SRgbToXyz
            ),
            "curve-hsl" => CompiledDevelopPlan.Compile(
                DevelopLit with
                {
                    ToneCurve = new ToneCurveSettings
                    {
                        Highlights = 20,
                        Shadows = -15,
                        Red = new DevelopCurve([new PointD(0, 0), new PointD(0.5, 0.62), new PointD(1, 1)]),
                    },
                    Hsl = new HslSettings
                    {
                        Red = new HslBand
                        {
                            Hue = 10,
                            Saturation = 20,
                            Luminance = -10,
                        },
                        Blue = new HslBand { Saturation = -30 },
                    },
                },
                depth,
                Matrix3.SRgbToXyz
            ),
            "vignette" => CompiledDevelopPlan.Compile(Vignetted(-40, 30), depth, Matrix3.SRgbToXyz),
            "vignette-lift" => CompiledDevelopPlan.Compile(Vignetted(35, 0), depth, Matrix3.SRgbToXyz),
            _ => DevelopPlan(name, depth),
        };

    internal static (float[] R, float[] G, float[] B) DevelopValues(int n, int seed, bool finiteOnly)
    {
        var rng = new Random(seed);
        var edges = finiteOnly ? DevelopEdges.Where(float.IsFinite).ToArray() : DevelopEdges;
        float Next() => rng.Next(4) == 0 ? edges[rng.Next(edges.Length)] : (float)(rng.NextDouble() * 1.5 - 0.2);
        var r = new float[n];
        var g = new float[n];
        var b = new float[n];
        for (int i = 0; i < n; i++)
        {
            r[i] = Next();
            g[i] = Next();
            b[i] = Next();
        }
        return (r, g, b);
    }

    // A quarter of the lanes at zero, the rest in [-0.2, 1]: lanes the vignette skips beside lanes it applies to.
    private static float[] DevelopMask(int n, int seed)
    {
        var rng = new Random(seed);
        return [.. Enumerable.Range(0, n).Select(_ => rng.Next(4) == 0 ? 0f : (float)(rng.NextDouble() * 1.2 - 0.2))];
    }

    // A camera profile with a HueSatMap, a look table and a tone curve, from seeded table values, so that the
    // lane helpers that leave the vector for the DCP tables and the profile's tone table all run.
    private static CompiledDevelopPlan DevelopProfilePlan(CheckContext context)
    {
        var random = context.Random(4040);
        DcpColorTable Table(DcpTableEncoding encoding)
        {
            const int hues = 6,
                saturations = 4,
                values = 2;
            float[] entries = new float[hues * saturations * values * 3];
            for (int k = 0; k < entries.Length; k += 3)
            {
                entries[k] = (float)((random.NextDouble() * 20) - 10);
                entries[k + 1] = (float)(0.8 + (random.NextDouble() * 0.4));
                entries[k + 2] = (float)(0.9 + (random.NextDouble() * 0.2));
            }
            return new DcpColorTable(hues, saturations, values, encoding, entries);
        }

        var profile = new DcpProfile(
            "darkraise-aot",
            "Sony ILCE-6400",
            21,
            0,
            [0.5991f, -0.1456f, -0.0455f, -0.4764f, 1.2135f, 0.2980f, -0.0707f, 0.1425f, 0.6701f],
            null,
            null,
            null,
            [new PointD(0, 0), new PointD(0.25, 0.3), new PointD(0.7, 0.78), new PointD(1, 1)],
            HueSatMap1: Table(DcpTableEncoding.Linear),
            LookTable: Table(DcpTableEncoding.Srgb)
        );
        var plan = CompiledDevelopPlan.Compile(
            DevelopLit,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(SonyCamera(), profile, "h")
        );
        context.Require(
            plan.HueSatMapForTests is not null && plan.LookTableForTests is not null && plan.ProfileToneLutForTests is not null,
            "the profile plan has no HueSatMap, look table or tone table"
        );
        return plan;
    }

    private static void DevelopFrontRow(CheckContext context)
    {
        const string label = "CompiledDevelopPlan.FrontRow";
        List<(string Name, CompiledDevelopPlan Plan, bool FiniteOnly)> plans =
        [
            .. FrontPlanNames.Select(name => (name, DevelopPlan(name), false)),
            ("profile", DevelopProfilePlan(context), true),
        ];

        foreach ((string name, CompiledDevelopPlan plan, bool finiteOnly) in plans)
        {
            RowKernel kernel = (r, g, b, _, width) => plan.FrontRow(r, g, b, width);
            string planLabel = $"{label}({name})";
            foreach (int n in DevelopLengths)
            {
                var (r, g, b) = DevelopValues(n, seed: n, finiteOnly);
                float[][] scalar = RowsAtEveryWidth(context, planLabel, r, g, b, null, kernel);
                float[] er = [.. r],
                    eg = [.. g],
                    eb = [.. b];
                for (int i = 0; i < n; i++)
                    plan.Front(ref er[i], ref eg[i], ref eb[i]);
                RowOracleAgrees(context, planLabel, "Front", [er, eg, eb], scalar);
            }
            DevelopSweep(context, planLabel, kernel, finiteOnly, masked: false, seed: 500);
        }
    }

    private static void DevelopBackRow(CheckContext context)
    {
        const string label = "CompiledDevelopPlan.BackRow";
        List<(string Name, CompiledDevelopPlan Plan, bool FiniteOnly, bool Vignette)> plans =
        [
            .. BackPlanNames.Select(name => (name, DevelopBackPlan(name), false, false)),
            ("curve-hsl", DevelopBackPlan("curve-hsl"), true, false),
            ("vignette", DevelopBackPlan("vignette"), false, true),
            ("vignette-lift", DevelopBackPlan("vignette-lift"), false, true),
            ("profile", DevelopProfilePlan(context), true, false),
        ];

        foreach ((string name, CompiledDevelopPlan plan, bool finiteOnly, bool vignette) in plans)
        {
            RowKernel kernel = (r, g, b, mask, width) => plan.BackRow(r, g, b, mask, width);
            string planLabel = $"{label}({name})";
            foreach (int n in DevelopLengths)
            {
                foreach (bool masked in vignette ? (bool[])[true, false] : [false])
                {
                    var (r, g, b) = DevelopValues(n, seed: 1000 + n, finiteOnly);
                    float[]? mask = masked ? DevelopMask(n, n) : null;
                    float[][] scalar = RowsAtEveryWidth(context, planLabel, r, g, b, mask, kernel);
                    float[] er = [.. r],
                        eg = [.. g],
                        eb = [.. b];
                    for (int i = 0; i < n; i++)
                        plan.Back(ref er[i], ref eg[i], ref eb[i], mask is null ? 0f : mask[i]);
                    RowOracleAgrees(context, planLabel, "Back", [er, eg, eb], scalar);
                }
            }
            DevelopSweep(context, planLabel, kernel, finiteOnly, masked: vignette, seed: 1500);
        }
    }

    // The C9 sweep: every length of one 256-bit step with and without the special values, then one long run.
    // A finite-only plan keeps its seeded values and replaces only the non-finite ones.
    private static void DevelopSweep(CheckContext context, string label, RowKernel kernel, bool finiteOnly, bool masked, int seed)
    {
        var random = context.Random(seed);
        float[] Channel(int n, bool mixed)
        {
            float[] values = SimdHarness.Floats(random, n, mixed);
            if (finiteOnly)
            {
                for (int i = 0; i < values.Length; i++)
                    values[i] = float.IsFinite(values[i]) ? values[i] : 0.5f;
            }
            return values;
        }

        List<(int Length, bool Mixed)> runs = [];
        foreach (int length in SimdHarness.Lengths(ColorRows.Lanes))
            runs.AddRange([(length, false), (length, true)]);
        runs.Add((10_000, true));
        foreach ((int length, bool mixed) in runs)
        {
            float[]? mask = masked ? DevelopMask(length, seed + length) : null;
            RowsAtEveryWidth(
                context,
                label,
                Channel(length, mixed),
                Channel(length, mixed),
                Channel(length, mixed),
                mask,
                kernel
            );
        }
    }

    private static float[][] RowsAtEveryWidth(
        CheckContext context,
        string label,
        float[] r,
        float[] g,
        float[] b,
        float[]? mask,
        RowKernel kernel
    )
    {
        float[][][] results = new float[3][][];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            Guarded<float>[] channels = [Guarded<float>.Copy(r), Guarded<float>.Copy(g), Guarded<float>.Copy(b)];
            Guarded<float>? lanes = mask is null ? null : Guarded<float>.Copy(mask);
            kernel(channels[0].Body, channels[1].Body, channels[2].Body, lanes is null ? default : lanes.Body, width);
            foreach (Guarded<float> channel in channels)
                SimdHarness.Intact(context, label, width, channel);
            if (lanes is not null && mask is not null)
                SimdHarness.Unchanged(context, label, width, lanes, mask);
            results[(int)width] = [.. channels.Select(c => c.Body.ToArray())];
        }

        NaNRule rule = SimdHarness.RuleFor([.. r, .. g, .. b], moveOrSelect: false);
        for (int channel = 0; channel < 3; channel++)
        {
            SimdHarness.Agree<float>(context, label, SimdWidth.V128, results[0][channel], results[1][channel], rule);
            SimdHarness.Agree<float>(context, label, SimdWidth.V256, results[0][channel], results[2][channel], rule);
        }
        return results[0];
    }

    private static void RowOracleAgrees(CheckContext context, string label, string form, float[][] expected, float[][] actual)
    {
        for (int channel = 0; channel < 3; channel++)
        {
            for (int i = 0; i < expected[channel].Length; i++)
            {
                uint e = BitConverter.SingleToUInt32Bits(expected[channel][i]);
                uint a = BitConverter.SingleToUInt32Bits(actual[channel][i]);
                context.Require(
                    e == a,
                    $"{label}: Scalar differs from the per-pixel {form} at channel {"rgb"[channel]} element {i}: 0x{e:X8} / 0x{a:X8}"
                );
            }
        }
    }
}
