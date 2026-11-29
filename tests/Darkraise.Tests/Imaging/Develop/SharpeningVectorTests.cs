using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Pixels;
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

    public static TheoryData<string, string> Widths()
    {
        var data = new TheoryData<string, string>();
        foreach (string look in Looks.Keys)
        foreach (string width in new[] { nameof(SimdWidth.V128), nameof(SimdWidth.V256) })
            data.Add(look, width);
        return data;
    }

    [Theory]
    [MemberData(nameof(Widths))]
    public void Apply_ChangesPixels_SoTheComparisonProvesSomething(string look, string width)
    {
        var pool = new PlanePool();
        int w = 23,
            h = 7,
            n = w * h;
        var input = Planes(n, seed: 5);
        using var r = Plane(pool, w, h, input.R);
        using var g = Plane(pool, w, h, input.G);
        using var b = Plane(pool, w, h, input.B);

        Sharpening.Apply(r, g, b, Looks[look], 0, pool, Enum.Parse<SimdWidth>(width));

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
}
