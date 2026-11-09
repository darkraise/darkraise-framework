using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class NoiseReductionVectorTests
{
    private static readonly SpatialSettings V036 = new(30, 25, 0, 1, 25, 0, 0, 0);

    private static readonly SpatialSettings Refined = V036 with
    {
        LuminanceDetail = 25,
        LuminanceContrast = 40,
        ColorDetail = 25,
        ColorSmoothness = 75,
    };

    private static readonly Dictionary<string, SpatialSettings> Looks = new()
    {
        ["v036"] = V036,
        ["refined"] = Refined,
        ["texture"] = Refined with { Texture = 50 },
        ["texture-only"] = new(0, 0, 0, 1, 25, 0, 0, 0, Texture: -40),
    };

    private static readonly (int W, int H)[] Sizes = [(8, 8), (13, 5), (11, 6), (67, 1), (17, 4), (23, 3), (10, 7), (71, 1)];

    public static TheoryData<string, int, int, int> Cases()
    {
        var data = new TheoryData<string, int, int, int>();
        foreach (string look in Looks.Keys)
        foreach (var (w, h) in Sizes)
            for (int level = 0; level <= 3; level++)
                data.Add(look, w, h, level);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Apply_VectorsAgreeWithScalarsBitForBit(string look, int w, int h, int level)
    {
        var s = Looks[look];
        var pool = new PlanePool();
        int n = w * h;
        var input = Planes(n, seed: 31 * w + h);
        using var sr = Plane(pool, w, h, input.R);
        using var sg = Plane(pool, w, h, input.G);
        using var sb = Plane(pool, w, h, input.B);
        using var vr = Plane(pool, w, h, input.R);
        using var vg = Plane(pool, w, h, input.G);
        using var vb = Plane(pool, w, h, input.B);

        NoiseReduction.Apply(sr, sg, sb, s, level, pool, vectorize: false);
        NoiseReduction.Apply(vr, vg, vb, s, level, pool, vectorize: true);

        SameBits(sr.Data, vr.Data, n);
        SameBits(sg.Data, vg.Data, n);
        SameBits(sb.Data, vb.Data, n);
        Assert.False(
            Enumerable
                .Range(0, n)
                .All(i =>
                    Bits(vr.Data[i]) == Bits(input.R[i])
                    && Bits(vg.Data[i]) == Bits(input.G[i])
                    && Bits(vb.Data[i]) == Bits(input.B[i])
                ),
            "noise reduction left every pixel as it was, so the comparison proves nothing"
        );
        sr.Dispose();
        sg.Dispose();
        sb.Dispose();
        vr.Dispose();
        vg.Dispose();
        vb.Dispose();
        Assert.Equal(0, pool.Outstanding);
    }

    private static (float[] R, float[] G, float[] B) Planes(int n, int seed)
    {
        var rng = new Random(seed);
        var r = new float[n];
        var g = new float[n];
        var b = new float[n];
        for (int i = 0; i < n; i++)
        {
            r[i] = (float)(rng.NextDouble() * 1.2 - 0.1);
            g[i] = (float)(rng.NextDouble() * 1.2 - 0.1);
            b[i] = (float)(rng.NextDouble() * 1.2 - 0.1);
        }
        return (r, g, b);
    }

    private static FloatPlane Plane(PlanePool pool, int w, int h, float[] values)
    {
        var plane = pool.Rent(w, h);
        values.CopyTo(plane.Data, 0);
        return plane;
    }

    private static int Bits(float v) => BitConverter.SingleToInt32Bits(v);

    private static void SameBits(float[] expected, float[] actual, int n)
    {
        for (int i = 0; i < n; i++)
            Assert.True(Bits(expected[i]) == Bits(actual[i]), $"index {i}: {actual[i]} differs from {expected[i]}");
    }
}
