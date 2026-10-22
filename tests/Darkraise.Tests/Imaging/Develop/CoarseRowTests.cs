using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CoarseRowTests
{
    private static CoefficientMap Map(int level, int w, int h, int seed)
    {
        var rng = new Random(seed);
        var a = new float[w * h];
        var b = new float[w * h];
        for (int i = 0; i < a.Length; i++)
        {
            a[i] = (float)(rng.NextDouble() * 3 - 1);
            b[i] = (float)(rng.NextDouble() * 2 - 0.5);
        }
        return new CoefficientMap(level, w, h, a, b);
    }

    public static TheoryData<int, int, int, int, int, int, int> SampleCases()
    {
        var data = new TheoryData<int, int, int, int, int, int, int>();
        foreach (var (w, h) in new[] { (1, 1), (2, 5), (9, 4), (23, 7), (40, 13) })
        foreach (int level in new[] { 0, 1, 2, 3 })
        foreach (var (x, y, count) in new[] { (0, 0, 8), (-13, -5, 40), (3, 2, 17), (30, 9, 33), (-2, 40, 1), (5, 6, 9) })
            data.Add(3, w, h, level, x, y, count);
        return data;
    }

    [Theory]
    [MemberData(nameof(SampleCases))]
    public void SampleRow_VectorsAgreeWithScalarsBitForBit(int mapLevel, int w, int h, int level, int x, int y, int count)
    {
        var map = Map(mapLevel, w, h, seed: 7 * w + h);
        var sa = new float[count];
        var sb = new float[count];
        var va = new float[count];
        var vb = new float[count];

        map.SampleRow(level, x, y, count, sa, sb, vectorize: false);
        map.SampleRow(level, x, y, count, va, vb, vectorize: true);

        for (int i = 0; i < count; i++)
        {
            map.Sample(level, x + i, y, out float a, out float b);
            Assert.True(Bits(a) == Bits(sa[i]) && Bits(b) == Bits(sb[i]), $"the scalar row differs from Sample at {i}");
        }
        SameBits(sa, va);
        SameBits(sb, vb);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    [InlineData(9, false)]
    [InlineData(23, true)]
    [InlineData(40, false)]
    [InlineData(67, true)]
    public void DehazeRow_VectorsAgreeWithScalarsBitForBit(int count, bool positive)
    {
        var rng = new Random(count);
        var haze = (0.82f, 0.9f, 0.77f);
        int start = 3,
            n = start + count + 2;
        var r = new float[n];
        var g = new float[n];
        var b = new float[n];
        var a = new float[count];
        var b0 = new float[count];
        for (int i = 0; i < n; i++)
        {
            r[i] = (float)(rng.NextDouble() * 1.4 - 0.2);
            g[i] = (float)(rng.NextDouble() * 1.4 - 0.2);
            b[i] = (float)(rng.NextDouble() * 1.4 - 0.2);
        }
        for (int i = 0; i < count; i++)
        {
            a[i] = (float)(rng.NextDouble() * 3 - 1);
            b0[i] = (float)(rng.NextDouble() * 2 - 0.5);
        }
        var sr = (float[])r.Clone();
        var sg = (float[])g.Clone();
        var sb = (float[])b.Clone();
        var vr = (float[])r.Clone();
        var vg = (float[])g.Clone();
        var vb = (float[])b.Clone();

        DehazeOp.ApplyRow(sr, sg, sb, start, count, a, b0, haze, positive, vectorize: false);
        DehazeOp.ApplyRow(vr, vg, vb, start, count, a, b0, haze, positive, vectorize: true);

        for (int i = 0; i < count; i++)
        {
            float er = r[start + i],
                eg = g[start + i],
                eb = b[start + i];
            DehazeOp.Apply(ref er, ref eg, ref eb, a[i], b0[i], haze, positive);
            Assert.True(
                Bits(er) == Bits(sr[start + i]) && Bits(eg) == Bits(sg[start + i]) && Bits(eb) == Bits(sb[start + i]),
                $"the scalar row differs from Apply at {i}"
            );
        }
        SameBits(sr, vr);
        SameBits(sg, vg);
        SameBits(sb, vb);
        Assert.Equal(r[0], vr[0]);
        Assert.Equal(r[n - 1], vr[n - 1]);
        if (count >= ColorRows.Lanes)
            Assert.Contains(Enumerable.Range(start, count), i => Bits(r[i]) != Bits(vr[i]));
    }

    private static int Bits(float v) => BitConverter.SingleToInt32Bits(v);

    private static void SameBits(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(Bits(expected[i]) == Bits(actual[i]), $"index {i}: {actual[i]} differs from {expected[i]}");
    }
}
