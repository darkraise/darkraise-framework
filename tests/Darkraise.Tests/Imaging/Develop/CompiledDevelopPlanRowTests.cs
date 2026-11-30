using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CompiledDevelopPlanRowTests
{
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
        var (r, g, b) = SimdChecks.DevelopValues(n, seed: n, finiteOnly);
        float[] er = [.. r],
            eg = [.. g],
            eb = [.. b];
        for (int i = 0; i < n; i++)
            plan.Front(ref er[i], ref eg[i], ref eb[i]);
        plan.FrontRow(r, g, b, SimdSupport.Detected);
        SameBits(er, r, "r");
        SameBits(eg, g, "g");
        SameBits(eb, b, "b");
    }

    internal static readonly int[] RowLengths = [1, 7, 255, 256, 257, 600];

    internal static readonly VignettePlacement Placement = new(1, Matrix3x2D.Identity, new RectD(0, 0, 900, 400));

    internal static void BackRowIsBack(CompiledDevelopPlan plan, int n, bool finiteOnly, float[]? mask)
    {
        var (r, g, b) = SimdChecks.DevelopValues(n, seed: 1000 + n, finiteOnly);
        float[] er = [.. r],
            eg = [.. g],
            eb = [.. b];
        for (int i = 0; i < n; i++)
            plan.Back(ref er[i], ref eg[i], ref eb[i], mask is null ? 0f : mask[i]);
        plan.BackRow(r, g, b, mask, SimdSupport.Detected);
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
        ProcessRowIsTheReference(
            SimdChecks.DevelopBackPlan(plan, depth == 16 ? PixelDepth.Unorm16 : PixelDepth.Unorm8),
            n,
            placed
        );
}

[Corpus]
public sealed class CompiledDevelopPlanProfileRowTests
{
    internal static CompiledDevelopPlan ProfilePlan(PixelDepth depth = PixelDepth.Unorm16)
    {
        var plan = CompiledDevelopPlan.Compile(
            SimdChecks.DevelopLit,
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
