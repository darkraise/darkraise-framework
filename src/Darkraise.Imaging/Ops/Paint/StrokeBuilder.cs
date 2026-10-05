using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Ops.Paint;

// Stroke pipeline (doc 05 §Stroke pipeline): pull-string stabilizer -> centripetal Catmull-Rom
// (alpha = 0.5) -> arc-length dab spacing. Pure geometry; no pixel writes here.
public sealed class StrokeBuilder
{
    private const double StabilizationRadiusPx = 40.0;
    private const double SampleTargetSpacingPx = 2.0; // curve-flattening density, independent of dab spacing
    private const int MinSamplesPerSegment = 8;
    private const int MaxSamplesPerSegment = 200;
    private const double Epsilon = 1e-9;

    private readonly BrushParameters _brush;
    private readonly double _spacing;
    private readonly double _stabilizationRadius;
    private readonly float _radius;
    private readonly List<PointD> _stab = new();
    private readonly PointD[] _sampleBuffer = new PointD[MaxSamplesPerSegment + 1];

    private PointD? _lastRawPoint;
    private int _processedSegments;
    private bool _firstDabEmitted;
    private PointD _lastFlattenedPoint;
    private double _distSinceLastDab;

    public StrokeBuilder(BrushParameters brush)
    {
        _brush = brush;
        _spacing = Math.Max(1.0, brush.SpacingFraction * brush.DiameterPx);
        _stabilizationRadius = StabilizationRadiusPx * brush.Stabilization;
        _radius = (float)(brush.DiameterPx / 2.0);
    }

    // Pull-string stabilizer: the anchor only advances once the raw point strays beyond the
    // string radius, and then only far enough to keep it R away (doc 05 §1). At R = 0 this is
    // the identity map — every raw point is appended unchanged.
    public void Add(in StrokePoint p)
    {
        _lastRawPoint = p.DocumentPoint;
        if (_stab.Count == 0)
        {
            _stab.Add(p.DocumentPoint);
            return;
        }

        var last = _stab[^1];
        double dx = p.DocumentPoint.X - last.X;
        double dy = p.DocumentPoint.Y - last.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist <= _stabilizationRadius)
            return;

        double t = (dist - _stabilizationRadius) / dist;
        _stab.Add(new PointD(last.X + dx * t, last.Y + dy * t));
    }

    // Processes every stabilized segment that is fully bounded by known neighbors, leaving the
    // trailing segment (which needs a point not yet seen) for the next Drain or for Finish.
    public void Drain(List<Dab> into) => ProcessAvailableSegments(into, drainToEnd: false);

    // Drains the pull-string to the exact final input point (bypassing the string radius) so the
    // stroke always reaches the cursor-up position, then walks every remaining segment using a
    // duplicated end point as the closing phantom control point.
    public void Finish(List<Dab> into)
    {
        if (_lastRawPoint is { } raw && (_stab.Count == 0 || _stab[^1] != raw))
            _stab.Add(raw);
        ProcessAvailableSegments(into, drainToEnd: true);
    }

    private void ProcessAvailableSegments(List<Dab> into, bool drainToEnd)
    {
        int n = _stab.Count;
        if (n == 0)
            return;

        if (!_firstDabEmitted)
        {
            EmitDab(into, _stab[0]);
            _firstDabEmitted = true;
            _lastFlattenedPoint = _stab[0];
            _distSinceLastDab = 0.0;
        }

        if (n < 2)
            return;

        int lastAvailableSegment = n - 2;
        int upperExclusive = drainToEnd ? lastAvailableSegment + 1 : lastAvailableSegment;
        for (int i = _processedSegments; i < upperExclusive; i++)
        {
            bool isFirstSegment = i == 0;
            bool isLastSegment = i == n - 2;
            var p0 = isFirstSegment ? _stab[0] : _stab[i - 1]; // duplicate-end phantom (doc 05 note)
            var p1 = _stab[i];
            var p2 = _stab[i + 1];
            var p3 = isLastSegment ? _stab[i + 1] : _stab[i + 2]; // duplicate-end phantom
            WalkSegment(into, p0, p1, p2, p3);
            _processedSegments = i + 1;
        }
    }

    private void WalkSegment(List<Dab> into, PointD p0, PointD p1, PointD p2, PointD p3)
    {
        double t0 = 0.0;
        double t1 = t0 + Math.Sqrt(Distance(p0, p1)); // centripetal (alpha = 0.5): dt = |chord|^0.5
        double t2 = t1 + Math.Sqrt(Distance(p1, p2));
        double t3 = t2 + Math.Sqrt(Distance(p2, p3));

        double segLen = Distance(p1, p2);
        int samples = (int)Math.Ceiling(segLen / SampleTargetSpacingPx);
        samples = Math.Clamp(samples, MinSamplesPerSegment, MaxSamplesPerSegment);

        for (int s = 0; s <= samples; s++)
        {
            double t = t1 + (t2 - t1) * s / samples;
            _sampleBuffer[s] = Evaluate(p0, p1, p2, p3, t0, t1, t2, t3, t);
        }

        for (int s = 0; s <= samples; s++)
            WalkTo(into, _sampleBuffer[s]);
    }

    // Consumes the flattened curve edge by edge, emitting a dab every `_spacing` of arc length
    // and carrying the fractional remainder (`_distSinceLastDab`) into the next edge/segment/Drain
    // call. Because each step only ever advances by the exact remaining need, and Euclidean
    // distance between two points can never exceed the path length between them, consecutive dab
    // centers are always <= `_spacing` apart even across a bend — the gapless guarantee holds
    // regardless of how finely the curve was flattened.
    private void WalkTo(List<Dab> into, PointD next)
    {
        double dx = next.X - _lastFlattenedPoint.X;
        double dy = next.Y - _lastFlattenedPoint.Y;
        double edgeLen = Math.Sqrt(dx * dx + dy * dy);
        if (edgeLen > Epsilon)
        {
            double consumed = 0.0;
            while (_distSinceLastDab + (edgeLen - consumed) >= _spacing - Epsilon)
            {
                double need = _spacing - _distSinceLastDab;
                consumed += need;
                double t = Math.Clamp(consumed / edgeLen, 0.0, 1.0);
                EmitDab(
                    into,
                    new PointD(_lastFlattenedPoint.X + dx * t, _lastFlattenedPoint.Y + dy * t)
                );
                _distSinceLastDab = 0.0;
            }
            _distSinceLastDab += edgeLen - consumed;
        }
        _lastFlattenedPoint = next;
    }

    private void EmitDab(List<Dab> into, PointD center) =>
        into.Add(new Dab(center, _radius, _brush.Flow, _brush.Hardness));

    // Generic recursive Catmull-Rom evaluator (Barry-Goldman form). Degenerate spans (ta == tb,
    // which only happens at the duplicated phantom endpoints) collapse to the far point: since a
    // and b are the same value there, any weighted combination equals that value too.
    private static PointD Evaluate(
        PointD p0,
        PointD p1,
        PointD p2,
        PointD p3,
        double t0,
        double t1,
        double t2,
        double t3,
        double t
    )
    {
        var a1 = WeightedLerp(p0, p1, t0, t1, t);
        var a2 = WeightedLerp(p1, p2, t1, t2, t);
        var a3 = WeightedLerp(p2, p3, t2, t3, t);
        var b1 = WeightedLerp(a1, a2, t0, t2, t);
        var b2 = WeightedLerp(a2, a3, t1, t3, t);
        return WeightedLerp(b1, b2, t1, t2, t);
    }

    private static PointD WeightedLerp(PointD a, PointD b, double ta, double tb, double t)
    {
        double denom = tb - ta;
        if (denom <= Epsilon)
            return b;
        double wa = (tb - t) / denom;
        double wb = (t - ta) / denom;
        return new PointD(a.X * wa + b.X * wb, a.Y * wa + b.Y * wb);
    }

    private static double Distance(PointD a, PointD b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
