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
}
