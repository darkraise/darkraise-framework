using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class SharpeningVectorTests
{
    private static readonly Dictionary<string, SpatialSettings> Looks = new()
    {
        ["unmasked"] = new(0, 0, 150, 3, 100, 0, 0, 0),
        ["limited"] = new(0, 0, 120, 2, 0, 0, 0, 0),
        ["half"] = new(0, 0, 90, 3, 40, 25, 0, 0),
        ["masked"] = new(0, 0, 200, 4, 70, 80, 0, 0),
    };

    private static readonly (int W, int H)[] Sizes =
    [
        (1, 9),
        (3, 3),
        (9, 4),
        (10, 5),
        (11, 6),
        (17, 4),
        (19, 3),
        (23, 7),
        (67, 2),
        (9, 1),
    ];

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
        var input = Planes(n, seed: 17 * w + h);
        using var sr = Plane(pool, w, h, input.R);
        using var sg = Plane(pool, w, h, input.G);
        using var sb = Plane(pool, w, h, input.B);
        using var vr = Plane(pool, w, h, input.R);
        using var vg = Plane(pool, w, h, input.G);
        using var vb = Plane(pool, w, h, input.B);

        Sharpening.Apply(sr, sg, sb, s, level, pool, vectorize: false);
        Sharpening.Apply(vr, vg, vb, s, level, pool, vectorize: true);

        SameBits(sr.Data, vr.Data, n);
        SameBits(sg.Data, vg.Data, n);
        SameBits(sb.Data, vb.Data, n);
        sr.Dispose();
        sg.Dispose();
        sb.Dispose();
        vr.Dispose();
        vg.Dispose();
        vb.Dispose();
        Assert.Equal(0, pool.Outstanding);
    }

    [Theory]
    [InlineData("unmasked")]
    [InlineData("limited")]
    [InlineData("half")]
    [InlineData("masked")]
    public void Apply_ChangesPixels_SoTheComparisonProvesSomething(string look)
    {
        var pool = new PlanePool();
        int w = 23,
            h = 7,
            n = w * h;
        var input = Planes(n, seed: 5);
        using var r = Plane(pool, w, h, input.R);
        using var g = Plane(pool, w, h, input.G);
        using var b = Plane(pool, w, h, input.B);

        Sharpening.Apply(r, g, b, Looks[look], 0, pool, vectorize: true);

        Assert.Contains(Enumerable.Range(0, n), i => Bits(r.Data[i]) != Bits(input.R[i]));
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
