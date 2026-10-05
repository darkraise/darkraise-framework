using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// Fixed, hand-authored input paths (doc 05 §Stroke pipeline test fixtures). The jittery line is a
// literal recorded array, not an RNG-generated one, so the stabilization metric is reproducible.
file static class TestPaths
{
    public static IReadOnlyList<PointD> WidelySpacedArc()
    {
        var pts = new List<PointD>();
        const double radius = 200.0;
        for (int i = 0; i <= 4; i++)
        {
            double angle = i * (Math.PI / 8); // 0, 22.5, 45, 67.5, 90 degrees: ~78px chords
            pts.Add(new PointD(radius * Math.Cos(angle), radius * Math.Sin(angle)));
        }
        return pts;
    }

    public static IReadOnlyList<PointD> StraightLine() =>
        [
            new PointD(0, 0),
            new PointD(50, 0),
            new PointD(130, 0),
            new PointD(180, 0),
            new PointD(260, 0),
            new PointD(310, 0),
        ];

    // Recorded (not generated at test time from a live formula) jittery mouse path: a roughly
    // 400px horizontal drag with a ~15px hand-tremor wobble.
    public static IReadOnlyList<PointD> RecordedJitteryLine() =>
        [
            new PointD(0.0, 5.841),
            new PointD(10.0, 14.195),
            new PointD(20.0, -3.833),
            new PointD(30.0, -14.737),
            new PointD(40.0, 1.748),
            new PointD(50.0, 14.984),
            new PointD(60.0, 0.372),
            new PointD(70.0, -14.932),
            new PointD(80.0, -2.484),
            new PointD(90.0, 14.58),
            new PointD(100.0, 4.547),
            new PointD(110.0, -13.937),
            new PointD(120.0, -6.518),
            new PointD(130.0, 13.015),
            new PointD(140.0, 8.36),
            new PointD(150.0, -11.832),
            new PointD(160.0, -10.034),
            new PointD(170.0, 10.412),
            new PointD(180.0, 11.507),
            new PointD(190.0, -8.785),
            new PointD(200.0, -12.75),
            new PointD(210.0, 6.981),
            new PointD(220.0, 13.737),
            new PointD(230.0, -5.037),
            new PointD(240.0, -14.45),
            new PointD(250.0, 2.993),
            new PointD(260.0, 14.873),
            new PointD(270.0, -0.889),
            new PointD(280.0, -14.999),
            new PointD(290.0, -1.233),
            new PointD(300.0, 14.825),
            new PointD(310.0, 3.33),
            new PointD(320.0, -14.353),
            new PointD(330.0, -5.361),
            new PointD(340.0, 13.595),
            new PointD(350.0, 7.284),
            new PointD(360.0, -12.564),
            new PointD(370.0, -9.062),
            new PointD(380.0, 11.282),
            new PointD(390.0, 10.658),
            new PointD(400.0, -9.775),
        ];
}

public sealed class StrokeBuilderTests
{
    private static double Dist(PointD a, PointD b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static void AddAll(StrokeBuilder b, IEnumerable<PointD> path)
    {
        foreach (var p in path)
            b.Add(new StrokePoint(p, 1f, PointerKind.Mouse, 0));
    }

    private static List<PointD> Centers(List<Dab> dabs)
    {
        var centers = new List<PointD>(dabs.Count);
        foreach (var d in dabs)
            centers.Add(d.Center);
        return centers;
    }

    private static List<PointD> EmitCenters(IReadOnlyList<PointD> path, float strength)
    {
        var b = new StrokeBuilder(
            new BrushParameters
            {
                DiameterPx = 20,
                SpacingFraction = 0.25f,
                Stabilization = strength,
            }
        );
        AddAll(b, path);
        var dabs = new List<Dab>();
        b.Finish(dabs);
        return Centers(dabs);
    }

    // RMS perpendicular deviation of the dab centers from a shared baseline (the raw path's start
    // and end), so a raw and a stabilized run are measured against the same reference line.
    private static double PerpDeviation(List<PointD> centers, PointD baseStart, PointD baseEnd)
    {
        double dx = baseEnd.X - baseStart.X;
        double dy = baseEnd.Y - baseStart.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        double ux = dx / len;
        double uy = dy / len;
        double sumSq = 0.0;
        foreach (var c in centers)
        {
            double px = c.X - baseStart.X;
            double py = c.Y - baseStart.Y;
            double perp = px * -uy + py * ux;
            sumSq += perp * perp;
        }
        return Math.Sqrt(sumSq / centers.Count);
    }

    [Fact]
    public void FastSparseInput_ProducesGaplessDabs_AlongFittedArc()
    {
        var b = new StrokeBuilder(
            new BrushParameters
            {
                DiameterPx = 20,
                SpacingFraction = 0.25f,
                Stabilization = 0,
            }
        );
        AddAll(b, TestPaths.WidelySpacedArc());
        var dabs = new List<Dab>();
        b.Finish(dabs);

        Assert.True(dabs.Count > 5); // sparse input still yields dense coverage
        for (int i = 1; i < dabs.Count; i++)
            Assert.True(Dist(dabs[i - 1].Center, dabs[i].Center) <= 0.25 * 20 + 1e-6); // <= spacing, no gaps
    }

    [Fact]
    public void Stabilization_ReducesPerpendicularDeviation_ByAtLeast50Percent()
    {
        var jitter = TestPaths.RecordedJitteryLine();
        var baseStart = jitter[0];
        var baseEnd = jitter[^1];

        double raw = PerpDeviation(EmitCenters(jitter, strength: 0f), baseStart, baseEnd);
        double smooth = PerpDeviation(EmitCenters(jitter, strength: 1f), baseStart, baseEnd);

        Assert.True(smooth <= 0.5 * raw, $"raw={raw}, smooth={smooth}");
    }

    [Fact]
    public void SpacingRemainderCarry_AcrossTwoDrainCalls_EqualsSingleFinish()
    {
        var path = TestPaths.WidelySpacedArc();
        var brush = new BrushParameters
        {
            DiameterPx = 20,
            SpacingFraction = 0.25f,
            Stabilization = 0,
        };

        // Whole: every point added up front, one Finish call.
        var whole = new StrokeBuilder(brush);
        AddAll(whole, path);
        var wholeDabs = new List<Dab>();
        whole.Finish(wholeDabs);

        // Split: drain after the first three points (leaves a trailing bounded segment pending),
        // then add the rest and finish.
        var split = new StrokeBuilder(brush);
        int splitAt = 3;
        int i = 0;
        foreach (var p in path)
        {
            split.Add(new StrokePoint(p, 1f, PointerKind.Mouse, 0));
            i++;
            if (i == splitAt)
                break;
        }
        var splitDabs = new List<Dab>();
        split.Drain(splitDabs);
        foreach (var p in Skip(path, splitAt))
            split.Add(new StrokePoint(p, 1f, PointerKind.Mouse, 0));
        split.Finish(splitDabs);

        Assert.Equal(wholeDabs.Count, splitDabs.Count);
        for (int d = 0; d < wholeDabs.Count; d++)
        {
            Assert.Equal(wholeDabs[d].Center.X, splitDabs[d].Center.X, 9);
            Assert.Equal(wholeDabs[d].Center.Y, splitDabs[d].Center.Y, 9);
            Assert.Equal(wholeDabs[d].Radius, splitDabs[d].Radius);
            Assert.Equal(wholeDabs[d].Flow, splitDabs[d].Flow);
            Assert.Equal(wholeDabs[d].TipHardness, splitDabs[d].TipHardness);
        }
    }

    private static IEnumerable<PointD> Skip(IReadOnlyList<PointD> path, int count)
    {
        for (int i = count; i < path.Count; i++)
            yield return path[i];
    }

    [Fact]
    public void StrengthZero_DabCentersLieOnRawPolyline()
    {
        var b = new StrokeBuilder(
            new BrushParameters
            {
                DiameterPx = 20,
                SpacingFraction = 0.25f,
                Stabilization = 0,
            }
        );
        AddAll(b, TestPaths.StraightLine());
        var dabs = new List<Dab>();
        b.Finish(dabs);

        Assert.True(dabs.Count > 10);
        foreach (var d in dabs)
        {
            Assert.True(Math.Abs(d.Center.Y) < 1e-6, $"y={d.Center.Y}"); // collinear input -> collinear dabs
            Assert.True(d.Center.X >= -1e-6 && d.Center.X <= 310 + 1e-6);
        }
    }

    [Fact]
    public void FirstDab_LandsExactlyAtStrokeStart()
    {
        var path = TestPaths.WidelySpacedArc();
        var b = new StrokeBuilder(
            new BrushParameters
            {
                DiameterPx = 20,
                SpacingFraction = 0.25f,
                Stabilization = 1, // strong smoothing must still not move the very first dab
            }
        );
        AddAll(b, path);
        var dabs = new List<Dab>();
        b.Finish(dabs);

        Assert.True(dabs.Count > 0);
        Assert.Equal(path[0].X, dabs[0].Center.X, 9);
        Assert.Equal(path[0].Y, dabs[0].Center.Y, 9);
    }
}
