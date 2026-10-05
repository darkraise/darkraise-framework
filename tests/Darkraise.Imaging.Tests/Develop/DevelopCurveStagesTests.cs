using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopCurveStagesTests
{
    private const float Eps = 2e-3f;

    private static DevelopCurve Curve(params (double X, double Y)[] points) =>
        new([.. points.Select(p => new PointD(p.X, p.Y))]);

    private static CompiledDevelopPlan Compile(
        DevelopParameters p,
        CameraColorSource? camera = null
    ) => CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz, camera: camera);

    private static DevelopParameters WithCurve(ToneCurveSettings t) =>
        DevelopParameters.Defaults with
        {
            ToneCurve = t,
        };

    // Identity camera matrix and unity gains, so only the pipeline's own stages act.
    private static RawCameraColor UnityCamera() =>
        new(
            [1f, 1f, 1f, 1f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Test",
            "Unity"
        );

    private static byte[] Render(CompiledDevelopPlan plan)
    {
        var src = new byte[4 * 64];
        for (int i = 0; i < 64; i++)
        {
            src[4 * i] = (byte)(i * 4);
            src[4 * i + 1] = (byte)(255 - i * 3);
            src[4 * i + 2] = (byte)(i * 7 % 256);
            src[4 * i + 3] = 255;
        }
        var dst = new byte[src.Length];
        plan.ProcessRow(src, dst);
        return dst;
    }

    [Fact]
    public void AnIdentityCurveAndAMovedSplit_CompileNoCurveStage_OnARenderedSource()
    {
        var p = WithCurve(
            new ToneCurveSettings { ShadowSplit = 40, Composite = Curve((0, 0), (1, 1)) }
        );
        var plan = Compile(p);

        Assert.False(plan.HasCurveStagesForTests);
        Assert.True(plan.IsPassthrough);
        Assert.Equal(Render(Compile(DevelopParameters.Defaults)), Render(plan));
    }

    [Fact]
    public void AnIdentityCurve_RendersExactlyAsDefaults_OnARawSource()
    {
        var camera = new EmbeddedCameraColor(UnityCamera());
        var p = WithCurve(new ToneCurveSettings { Red = Curve((0, 0), (1, 1)) });

        Assert.Equal(
            Render(Compile(DevelopParameters.Defaults, camera)),
            Render(Compile(p, camera))
        );
    }

    [Fact]
    public void ARedCurve_MovesOnlyRed()
    {
        var plan = Compile(
            WithCurve(new ToneCurveSettings { Red = Curve((0, 0), (0.5, 0.8), (1, 1)) })
        );

        var (r, g, b) = plan.DisplayReferredForTests(0.5f, 0.5f, 0.5f);

        Assert.Equal(0.8f, r, Eps);
        Assert.Equal(0.5f, g, Eps);
        Assert.Equal(0.5f, b, Eps);
    }

    [Fact]
    public void TheCompositeCurve_IsTheSplineTable_AppliedPerChannel()
    {
        var composite = Curve((0, 0), (0.5, 0.7), (1, 1));
        var plan = Compile(WithCurve(new ToneCurveSettings { Composite = composite }));
        var table = CubicSpline.BuildLut(composite.Points, 1024);

        var (r, g, b) = plan.DisplayReferredForTests(0.8f, 0.4f, 0.2f);

        Assert.Equal(CompiledDevelopPlan.SampleUnitLut(table, 0.8f), r, Eps);
        Assert.Equal(CompiledDevelopPlan.SampleUnitLut(table, 0.4f), g, Eps);
        Assert.Equal(CompiledDevelopPlan.SampleUnitLut(table, 0.2f), b, Eps);
    }

    /// <summary>D65: per-channel curves run before the composite, as the editor's LutAdjustment does.
    /// Composite-first would give R = RedCurve(0.25), about 0.46, instead of 0.4.</summary>
    [Fact]
    public void ChannelCurves_RunBeforeTheComposite()
    {
        var plan = Compile(
            WithCurve(
                new ToneCurveSettings
                {
                    Red = Curve((0, 0), (0.5, 0.8), (1, 1)),
                    Composite = Curve((0, 0), (1, 0.5)),
                }
            )
        );

        var (r, g, _) = plan.DisplayReferredForTests(0.5f, 0.5f, 0.5f);

        Assert.Equal(0.4f, r, Eps);
        Assert.Equal(0.25f, g, Eps);
    }

    [Fact]
    public void TheParametricCurve_HoldsBlackAndWhite_AtEveryExtreme()
    {
        foreach (var t in Extremes())
        {
            Assert.Equal(0.0, ParametricCurve.Evaluate(t, 0), 9);
            Assert.Equal(1.0, ParametricCurve.Evaluate(t, 1), 9);
        }
    }

    [Fact]
    public void TheParametricCurve_IsMonotone_AtEveryExtremeAndSplit()
    {
        foreach (var t in Extremes())
        {
            var lut = ParametricCurve.BuildMaster(t, 1024)!;
            for (int i = 1; i < lut.Length; i++)
                Assert.True(
                    lut[i] >= lut[i - 1],
                    $"not monotone at {i} for {t}: {lut[i - 1]} then {lut[i]}"
                );
        }
    }

    [Fact]
    public void EachRegionSlider_MovesOnlyItsOwnRegion()
    {
        var baseline = new ToneCurveSettings();
        double[] edges = [0, 0.25, 0.5, 0.75, 1];
        var sliders = new Func<ToneCurveSettings, ToneCurveSettings>[]
        {
            t => t with { Shadows = 100 },
            t => t with { Darks = 100 },
            t => t with { Lights = 100 },
            t => t with { Highlights = 100 },
        };
        for (int region = 0; region < 4; region++)
        {
            var t = sliders[region](baseline);
            double lo = edges[region],
                hi = edges[region + 1];
            for (int i = 0; i <= 1000; i++)
            {
                double x = i / 1000.0;
                double y = ParametricCurve.Evaluate(t, x);
                if (x <= lo || x >= hi)
                    Assert.Equal(x, y, 9);
            }
            Assert.True(ParametricCurve.Evaluate(t, (lo + hi) / 2) > (lo + hi) / 2);
        }
    }

    private static IEnumerable<ToneCurveSettings> Extremes()
    {
        (double S, double M, double H)[] splits =
        [
            (10, 15, 20),
            (25, 50, 75),
            (80, 85, 90),
            (10, 50, 90),
        ];
        foreach (var (s, m, h) in splits)
            for (int mask = 0; mask < 16; mask++)
                yield return new ToneCurveSettings
                {
                    Shadows = (mask & 1) != 0 ? 100 : -100,
                    Darks = (mask & 2) != 0 ? 100 : -100,
                    Lights = (mask & 4) != 0 ? 100 : -100,
                    Highlights = (mask & 8) != 0 ? 100 : -100,
                    ShadowSplit = s,
                    MidtoneSplit = m,
                    HighlightSplit = h,
                };
    }
}
