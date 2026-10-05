using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CoarsePassTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CompiledDevelopPlan Plan(double clarity, double dehaze) =>
        CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults with
            {
                Presence = new PresenceSettings { Clarity = clarity, Dehaze = dehaze },
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );

    // A synthetic hazed scene, I = J·t + A·(1 − t) in linear sRGB, encoded to bytes. The right tenth is
    // pure haze, and J keeps one channel near zero everywhere, which is what the dark-channel prior
    // assumes of a haze-free scene.
    private static readonly (float R, float G, float B) Haze = (0.75f, 0.8f, 0.85f);
    private const int HazeWidth = 512,
        HazeHeight = 256;

    private static float Transmission(int x) => Math.Max(0f, 1f - x / (0.9f * (HazeWidth - 1)));

    private static byte Encode(float linear) =>
        Depth8.FromUnit(SrgbTransfer.Encode(Math.Clamp(linear, 0f, 1f)));

    private static (byte B, byte G, byte R) Hazed(int x, int y)
    {
        uint hash = (uint)((x / 4) * 73856093) ^ (uint)((y / 4) * 19349663);
        hash ^= hash >> 13;
        hash *= 0x5bd1e995;
        float n1 = (hash & 0xFF) / 255f,
            n2 = ((hash >> 8) & 0xFF) / 255f;
        float jr = 0.1f + 0.5f * n1,
            jg = 0.1f + 0.4f * n2,
            jb = 0.02f;
        float t = Transmission(x);
        return (
            Encode(jb * t + Haze.B * (1 - t)),
            Encode(jg * t + Haze.G * (1 - t)),
            Encode(jr * t + Haze.R * (1 - t))
        );
    }

    private static (float R, float G, float B) FrontOf(
        CompiledDevelopPlan plan,
        (byte B, byte G, byte R) px
    )
    {
        float r = px.R / 255f,
            g = px.G / 255f,
            b = px.B / 255f;
        plan.Front(ref r, ref g, ref b);
        return (r, g, b);
    }

    private static double FarContrast(
        CompiledDevelopPlan plan,
        Func<int, int, (float R, float G, float B), (float R, float G, float B)> transform
    )
    {
        var luma = new List<double>();
        for (int y = 0; y < HazeHeight; y += 2)
        for (int x = HazeWidth / 2; x < HazeWidth * 8 / 10; x += 2)
        {
            var (r, g, b) = transform(x, y, FrontOf(plan, Hazed(x, y)));
            luma.Add(WorkingLuma.Of(r, g, b));
        }
        double mean = luma.Average();
        return Math.Sqrt(luma.Select(v => (v - mean) * (v - mean)).Average());
    }

    [Fact]
    public void TheCoarsePass_RunsAtTheCoarseLevel_OverWholePixels()
    {
        using var h = DevelopTestHarness.WithPaintedSource(801, 201);
        using var pyramid = h.CreateSourcePyramid();

        var result = CoarsePass.Build(Plan(40, 0), pyramid, new PlanePool(), Ct);

        Assert.Equal(1, result.Level);
        Assert.Equal(400, result.Clarity!.Width);
        Assert.Equal(100, result.Clarity.Height);
        Assert.Null(result.Dehaze);
    }

    [Fact]
    public void Dehaze_RecoversTheHazeColour()
    {
        using var h = DevelopTestHarness.WithPaintedSource(HazeWidth, HazeHeight, Hazed);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(0, 100);

        var result = CoarsePass.Build(plan, pyramid, new PlanePool(), Ct);

        var expected = FrontOf(plan, Hazed(HazeWidth - 1, 0));
        Assert.InRange(result.Haze.R, expected.R * 0.95f, expected.R * 1.05f);
        Assert.InRange(result.Haze.G, expected.G * 0.95f, expected.G * 1.05f);
        Assert.InRange(result.Haze.B, expected.B * 0.95f, expected.B * 1.05f);
        Assert.Null(result.Clarity);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(-50, false)]
    public void Dehaze_RaisesOrLowersTheFarContrast(double dehaze, bool raises)
    {
        using var h = DevelopTestHarness.WithPaintedSource(HazeWidth, HazeHeight, Hazed);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(0, dehaze);
        var result = CoarsePass.Build(plan, pyramid, new PlanePool(), Ct);
        var map = result.Dehaze!;

        double before = FarContrast(plan, (_, _, p) => p);
        double after = FarContrast(
            plan,
            (x, y, p) =>
            {
                map.Sample(0, x, y, out float a, out float b0);
                float r = p.R,
                    g = p.G,
                    b = p.B;
                DehazeOp.Apply(ref r, ref g, ref b, a, b0, result.Haze, dehaze > 0);
                return (r, g, b);
            }
        );

        Assert.Equal(raises, after > before);
    }

    [Fact]
    public void Clarity_OnAFlatSource_FindsNoDetail()
    {
        using var h = DevelopTestHarness.WithPaintedSource(300, 200, (_, _) => (90, 120, 150));
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(60, 0);
        var result = CoarsePass.Build(plan, pyramid, new PlanePool(), Ct);
        var (r, g, b) = FrontOf(plan, (90, 120, 150));
        float l = ClarityOp.Log(r, g, b);

        var map = result.Clarity!;
        for (int i = 0; i < map.A.Length; i++)
            Assert.True(MathF.Abs(map.A[i] * l + map.B[i] - l) < 1e-3f, $"pixel {i}");
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(-100, false)]
    public void Clarity_RaisesOrLowersLocalContrast_OnATexturedPicture(double clarity, bool raises)
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(clarity, 0);
        var map = CoarsePass.Build(plan, pyramid, new PlanePool(), Ct).Clarity!;
        float gain = ClarityOp.Gain((float)clarity);

        // The spread of log luminance over 8×8 blocks, before and after, averaged over the picture.
        double before = 0,
            after = 0;
        int blocks = 0;
        for (int by = 0; by < 512; by += 8)
        for (int bx = 0; bx < 512; bx += 8)
        {
            var original = new List<double>();
            var changed = new List<double>();
            for (int y = by; y < by + 8; y++)
            for (int x = bx; x < bx + 8; x++)
            {
                var (r, g, b) = FrontOf(plan, DevelopTestHarness.Texture(x, y));
                original.Add(ClarityOp.Log(r, g, b));
                map.Sample(0, x, y, out float a, out float b0);
                ClarityOp.Apply(ref r, ref g, ref b, a, b0, gain);
                changed.Add(ClarityOp.Log(r, g, b));
            }
            before += Spread(original);
            after += Spread(changed);
            blocks++;
        }

        Assert.Equal(raises, after / blocks > before / blocks);

        static double Spread(List<double> v)
        {
            double mean = v.Average();
            return Math.Sqrt(v.Select(x => (x - mean) * (x - mean)).Average());
        }
    }

    [Fact]
    public void TwoPyramidsOverOneSource_GiveTheSameResult()
    {
        using var h = DevelopTestHarness.WithPaintedSource(1600, 1200);
        var plan = Plan(50, 40);
        CoarseResult first,
            second;
        using (var pyramid = h.CreateSourcePyramid())
            first = CoarsePass.Build(plan, pyramid, new PlanePool(), Ct);
        using (var pyramid = h.CreateSourcePyramid())
            second = CoarsePass.Build(plan, pyramid, new PlanePool(), Ct);

        Assert.Equal(first.Haze, second.Haze);
        Assert.Equal(first.Dehaze!.A, second.Dehaze!.A);
        Assert.Equal(first.Clarity!.B, second.Clarity!.B);
    }

    [Fact]
    public void TheCoarsePass_ReturnsEveryPlane()
    {
        using var h = DevelopTestHarness.WithPaintedSource(400, 300);
        using var pyramid = h.CreateSourcePyramid();
        var pool = new PlanePool();
        CoarsePass.Build(Plan(50, 40), pyramid, pool, Ct);
        Assert.Equal(0, pool.Outstanding);
    }
}
