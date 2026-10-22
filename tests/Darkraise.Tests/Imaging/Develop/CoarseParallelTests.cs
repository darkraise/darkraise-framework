using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

// The coarse build on a team must write the bytes the serial build writes: every line, row and pixel is
// independent, so only the schedule differs.
public sealed class CoarseParallelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static float[] Noise(int n, int seed)
    {
        var rng = new Random(seed);
        var a = new float[n];
        for (int i = 0; i < n; i++)
            a[i] = (float)rng.NextDouble();
        return a;
    }

    private static void SameBits(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(
                BitConverter.SingleToInt32Bits(expected[i]) == BitConverter.SingleToInt32Bits(actual[i]),
                $"index {i}: {expected[i]} against {actual[i]}"
            );
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(17, 11, 3)]
    [InlineData(9, 23, 6)]
    [InlineData(300, 200, 5)]
    public void BoxMean_OnATeam_IsBitEqualToSerial(int w, int h, int r)
    {
        var src = Noise(w * h, 11);
        var serial = new float[w * h];
        var parallel = new float[w * h];
        using var team = new CoarseTeam(3);

        CoarseKernels.BoxMean(src, serial, new float[w * h], w, h, r);
        CoarseKernels.BoxMean(src, parallel, new float[w * h], w, h, r, team);

        SameBits(serial, parallel);
        Assert.Equal((h > 1 ? 1 : 0) + (w > 1 ? 1 : 0), team.JobsForTests);
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(23, 19, 1)]
    [InlineData(7, 30, 5)]
    [InlineData(300, 200, 6)]
    public void MinFilter_OnATeam_IsBitEqualToSerial(int w, int h, int r)
    {
        var src = Noise(w * h, 12);
        var serial = new float[w * h];
        var parallel = new float[w * h];
        using var team = new CoarseTeam(3);

        CoarseKernels.MinFilter(src, serial, new float[w * h], w, h, r);
        CoarseKernels.MinFilter(src, parallel, new float[w * h], w, h, r, team);

        SameBits(serial, parallel);
        Assert.Equal((h > 1 ? 1 : 0) + (w > 1 ? 1 : 0), team.JobsForTests);
    }

    [Theory]
    [InlineData(31, 17, 2)]
    [InlineData(300, 200, 6)]
    public void GuidedCoefficients_OnATeam_AreBitEqualToSerial(int w, int h, int r)
    {
        var guide = Noise(w * h, 13);
        var input = Noise(w * h, 14);
        var pool = new PlanePool();
        float[] a0 = new float[w * h],
            b0 = new float[w * h],
            a1 = new float[w * h],
            b1 = new float[w * h];
        using var team = new CoarseTeam(3);

        CoarseKernels.GuidedCoefficients(guide, input, w, h, r, 0.1f, a0, b0, pool);
        CoarseKernels.GuidedCoefficients(guide, input, w, h, r, 0.1f, a1, b1, pool, team);

        SameBits(a0, a1);
        SameBits(b0, b1);
        Assert.Equal(15, team.JobsForTests);
    }

    [Theory]
    [InlineData(40, 0)]
    [InlineData(0, 100)]
    [InlineData(0, -60)]
    [InlineData(55, 80)]
    public void TheCoarsePass_OnATeam_IsBitEqualToSerial(double clarity, double dehaze)
    {
        using var h = DevelopTestHarness.WithPaintedSource(
            1203,
            701,
            (x, y) =>
            {
                uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663);
                hash ^= hash >> 13;
                hash *= 0x5bd1e995;
                return ((byte)(hash >> 3), (byte)(60 + x / 8), (byte)(30 + y / 4));
            }
        );
        using var pyramid = h.CreateSourcePyramid();
        var plan = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults with
            {
                Presence = new PresenceSettings { Clarity = clarity, Dehaze = dehaze },
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );
        using var team = new CoarseTeam(3);

        var serial = CoarsePass.Build(plan, pyramid, new PlanePool(), team: null, Ct);
        var parallel = CoarsePass.Build(plan, pyramid, new PlanePool(), team, Ct);

        Assert.Equal(serial.Haze, parallel.Haze);
        Assert.Equal(serial.Dehaze is null, parallel.Dehaze is null);
        Assert.Equal(serial.Clarity is null, parallel.Clarity is null);
        if (serial.Dehaze is { } d)
        {
            SameBits(d.A, parallel.Dehaze!.A);
            SameBits(d.B, parallel.Dehaze.B);
        }
        if (serial.Clarity is { } c)
        {
            SameBits(c.A, parallel.Clarity!.A);
            SameBits(c.B, parallel.Clarity.B);
        }
    }
}
