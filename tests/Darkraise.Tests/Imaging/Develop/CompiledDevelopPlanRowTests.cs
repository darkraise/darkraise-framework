using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CompiledDevelopPlanRowTests
{
    internal static readonly int[] Lengths = [1, 7, 8, 9, 64, 67, 300];

    internal static readonly DevelopParameters Lit = DevelopParameters.Defaults with
    {
        Tone = DevelopParameters.Defaults.Tone with { ExposureEv = 0.4 },
    };

    internal static readonly float[] Edges =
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

    internal static CompiledDevelopPlan Plan(string name, PixelDepth depth = PixelDepth.Unorm8) =>
        name switch
        {
            "rendered" => CompiledDevelopPlan.Compile(Lit, depth, Matrix3.SRgbToXyz),
            "white-balanced" => CompiledDevelopPlan.Compile(
                Lit with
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
            "exact" => CompiledDevelopPlan.Compile(Lit, depth, Matrix3.SRgbToXyz, exactTransfer: true),
            "raw" => CompiledDevelopPlan.Compile(
                Lit,
                depth,
                Matrix3.SRgbToXyz,
                camera: new EmbeddedCameraColor(RawColorMathTests.SonyCamera())
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such plan"),
        };

    internal static (float[] R, float[] G, float[] B) Values(int n, int seed, bool finiteOnly)
    {
        var rng = new Random(seed);
        var edges = finiteOnly ? Edges.Where(float.IsFinite).ToArray() : Edges;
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

    internal static void SameBits(float[] expected, float[] actual, string channel)
    {
        for (int i = 0; i < expected.Length; i++)
            Assert.True(
                BitConverter.SingleToInt32Bits(expected[i]) == BitConverter.SingleToInt32Bits(actual[i]),
                $"{channel}[{i}]: {actual[i]} where the per-pixel form gives {expected[i]}"
            );
    }

    internal static void FrontRowIsFront(CompiledDevelopPlan plan, int n, bool finiteOnly)
    {
        var (r, g, b) = Values(n, seed: n, finiteOnly);
        float[] er = [.. r],
            eg = [.. g],
            eb = [.. b];
        for (int i = 0; i < n; i++)
            plan.Front(ref er[i], ref eg[i], ref eb[i]);
        plan.FrontRow(r, g, b, vectorize: true);
        SameBits(er, r, "r");
        SameBits(eg, g, "g");
        SameBits(eb, b, "b");
    }

    public static TheoryData<string, int> FrontCases()
    {
        var data = new TheoryData<string, int>();
        foreach (string plan in (string[])["rendered", "white-balanced", "exact", "raw"])
        foreach (int n in Lengths)
            data.Add(plan, n);
        return data;
    }

    [Theory]
    [MemberData(nameof(FrontCases))]
    public void FrontRow_IsFront_BitForBit(string plan, int n) => FrontRowIsFront(Plan(plan), n, finiteOnly: false);

    internal static readonly int[] RowLengths = [1, 7, 255, 256, 257, 600];

    internal static readonly VignettePlacement Placement = new(1, Matrix3x2D.Identity, new RectD(0, 0, 900, 400));

    private static DevelopParameters Vignetted(double amount, double highlights) =>
        Lit with
        {
            Effects = new EffectsSettings
            {
                Vignette = new VignetteSettings { Amount = amount, Highlights = highlights },
            },
        };

    internal static CompiledDevelopPlan BackPlan(string name, PixelDepth depth = PixelDepth.Unorm8) =>
        name switch
        {
            "presence" => CompiledDevelopPlan.Compile(
                Lit with
                {
                    Presence = new PresenceSettings { Vibrance = 30, Saturation = -20 },
                },
                depth,
                Matrix3.SRgbToXyz
            ),
            "tone" => CompiledDevelopPlan.Compile(
                Lit with
                {
                    Tone = Lit.Tone with { Contrast = 30, Highlights = -40, Shadows = 35, Whites = 20, Blacks = -15 },
                },
                depth,
                Matrix3.SRgbToXyz
            ),
            "curve-hsl" => CompiledDevelopPlan.Compile(
                Lit with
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
            _ => Plan(name, depth),
        };

    // A quarter of the lanes at zero, the rest in [-0.2, 1]: lanes the vignette skips beside lanes it applies to.
    internal static float[] Mask(int n, int seed)
    {
        var rng = new Random(seed);
        return [.. Enumerable.Range(0, n).Select(_ => rng.Next(4) == 0 ? 0f : (float)(rng.NextDouble() * 1.2 - 0.2))];
    }

    internal static void BackRowIsBack(CompiledDevelopPlan plan, int n, bool finiteOnly, float[]? mask)
    {
        var (r, g, b) = Values(n, seed: 1000 + n, finiteOnly);
        float[] er = [.. r],
            eg = [.. g],
            eb = [.. b];
        for (int i = 0; i < n; i++)
            plan.Back(ref er[i], ref eg[i], ref eb[i], mask is null ? 0f : mask[i]);
        plan.BackRow(r, g, b, mask, vectorize: true);
        SameBits(er, r, "r");
        SameBits(eg, g, "g");
        SameBits(eb, b, "b");
    }

    internal static void ProcessRowIsTheReference(CompiledDevelopPlan plan, int n, bool placed)
    {
        int bytes = n * (plan.Depth == PixelDepth.Unorm16 ? 8 : 4);
        var source = new byte[bytes];
        new Random(n * 3 + bytes).NextBytes(source);
        var expected = new byte[bytes];
        var actual = new byte[bytes];
        if (placed)
        {
            plan.ProcessRowReferenceForTests(source, expected, Placement, 40, 150);
            plan.ProcessRow(source, actual, Placement, 40, 150);
        }
        else
        {
            plan.ProcessRowReferenceForTests(source, expected);
            plan.ProcessRow(source, actual);
        }
        Assert.Equal(expected, actual);
    }

    public static TheoryData<string, int> BackCases()
    {
        var data = new TheoryData<string, int>();
        foreach (string plan in (string[])["rendered", "presence", "tone", "exact", "raw", "curve-hsl"])
        foreach (int n in Lengths)
            data.Add(plan, n);
        return data;
    }

    [Theory]
    [MemberData(nameof(BackCases))]
    public void BackRow_IsBack_BitForBit(string plan, int n) =>
        BackRowIsBack(BackPlan(plan), n, finiteOnly: plan == "curve-hsl", mask: null);

    public static TheoryData<string, int, bool> VignetteCases()
    {
        var data = new TheoryData<string, int, bool>();
        foreach (string plan in (string[])["vignette", "vignette-lift"])
        foreach (int n in Lengths)
        foreach (bool masked in (bool[])[true, false])
            data.Add(plan, n, masked);
        return data;
    }

    [Theory]
    [MemberData(nameof(VignetteCases))]
    public void BackRow_IsBack_WithTheVignette(string plan, int n, bool masked) =>
        BackRowIsBack(BackPlan(plan), n, finiteOnly: false, mask: masked ? Mask(n, n) : null);

    // 8-bit input is divided by 255, and x / 255f differs from x * (1f / 255f) in the last bit for half the byte
    // values. A last-bit difference reaches the output byte only where the result sits on a rounding boundary,
    // so the exposure sweep gives every byte value many chances to land on one.
    [Fact]
    public void ProcessRow_8Bit_IsThePerPixelLoop_ForEveryByteValueAcrossExposures()
    {
        var source = new byte[256 * 4];
        for (int i = 0; i < 256; i++)
        {
            source[i * 4] = (byte)i;
            source[i * 4 + 1] = (byte)(i + 85);
            source[i * 4 + 2] = (byte)(i + 170);
            source[i * 4 + 3] = 255;
        }
        var expected = new byte[source.Length];
        var actual = new byte[source.Length];
        for (int step = -100; step <= 100; step++)
        {
            var plan = CompiledDevelopPlan.Compile(
                DevelopParameters.Defaults with
                {
                    Tone = DevelopParameters.Defaults.Tone with { ExposureEv = step * 0.05 },
                },
                PixelDepth.Unorm8,
                Matrix3.SRgbToXyz
            );
            plan.ProcessRowReferenceForTests(source, expected);
            plan.ProcessRow(source, actual);
            Assert.True(expected.AsSpan().SequenceEqual(actual), $"exposure {step * 0.05}");
        }
    }

    public static TheoryData<string, int, int, bool> ProcessRowCases()
    {
        var data = new TheoryData<string, int, int, bool>();
        foreach (string plan in (string[])["rendered", "presence", "curve-hsl", "vignette", "vignette-lift", "raw", "exact"])
        foreach (int n in RowLengths)
        foreach (int depth in (int[])[8, 16])
        foreach (bool placed in (bool[])[false, true])
            data.Add(plan, n, depth, placed);
        return data;
    }

    [Theory]
    [MemberData(nameof(ProcessRowCases))]
    public void ProcessRow_IsThePerPixelLoop(string plan, int n, int depth, bool placed) =>
        ProcessRowIsTheReference(BackPlan(plan, depth == 16 ? PixelDepth.Unorm16 : PixelDepth.Unorm8), n, placed);
}

[Corpus]
public sealed class CompiledDevelopPlanProfileRowTests
{
    internal static CompiledDevelopPlan ProfilePlan(PixelDepth depth = PixelDepth.Unorm16)
    {
        var plan = CompiledDevelopPlan.Compile(
            CompiledDevelopPlanRowTests.Lit,
            depth,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(RawColorMathTests.SonyCamera(), DcpReader.Read(DcpTestCorpus.SonyAdobeStandard()), "h")
        );
        Assert.NotNull(plan.HueSatMapForTests);
        Assert.NotNull(plan.LookTableForTests);
        return plan;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(64)]
    [InlineData(67)]
    [InlineData(300)]
    public void FrontRow_IsFront_ThroughAProfileWithBothTables(int n) =>
        CompiledDevelopPlanRowTests.FrontRowIsFront(ProfilePlan(), n, finiteOnly: true);

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(67)]
    [InlineData(300)]
    public void BackRow_IsBack_ThroughAProfile(int n) =>
        CompiledDevelopPlanRowTests.BackRowIsBack(ProfilePlan(), n, finiteOnly: true, mask: null);

    [Theory]
    [InlineData(1, 8)]
    [InlineData(257, 8)]
    [InlineData(600, 8)]
    [InlineData(1, 16)]
    [InlineData(257, 16)]
    [InlineData(600, 16)]
    public void ProcessRow_IsThePerPixelLoop_ThroughAProfile(int n, int depth) =>
        CompiledDevelopPlanRowTests.ProcessRowIsTheReference(
            ProfilePlan(depth == 16 ? PixelDepth.Unorm16 : PixelDepth.Unorm8),
            n,
            placed: false
        );
}
