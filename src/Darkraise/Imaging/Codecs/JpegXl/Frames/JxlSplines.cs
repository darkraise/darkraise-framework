// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/splines.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// Splines: centripetal Catmull-Rom curves through quantised control points, drawn as Gaussian segments one pixel apart
// whose colour and width follow a 32-coefficient DCT along the arc, added to the X, Y and B planes before upsampling.
// Highway's MulAdd is fused, as in JxlDct; ContinuousIDCT sums its eight lanes in the order AVX2's SumOfLanes does.
// With FastCosf and FastErff of base/fast_math-inl.h and SplineStage of render_pipeline/stage_splines.cc.
internal sealed class JxlSplines
{
    private const int QuantizationAdjustmentContext = 0;
    private const int StartingPositionContext = 1;
    private const int NumSplinesContext = 2;
    private const int NumControlPointsContext = 3;
    private const int ControlPointsContext = 4;
    private const int DctContext = 5;
    private const int NumContexts = 6;
    private const long MaxNumControlPoints = 1L << 20;
    private const long MaxNumControlPointsPerPixelRatio = 2;
    private const float DesiredRenderingDistance = 1.0f;
    private const float Sqrt2 = 1.41421356237f;
    private const float Sqrt05 = 0.70710678118f;
    private const float Pi = (float)Math.PI;

    private static readonly float[] ChannelWeight = [0.0042f, 0.075f, 0.07f, .3333f];

    // What one segment costs: its record and colour array, and its slot in the list (whose growth doubles it).
    private const long SegmentBytes = 96;

    private readonly List<Segment> _segments = [];
    private readonly (long X, long Y)[] _startingPoints;
    private readonly int _quantizationAdjustment;
    private readonly Quantized[] _splines;
    private int[] _segmentIndices = [];
    private int[] _segmentYStart = [];
    private long _segmentRows;

    private JxlSplines((long X, long Y)[] startingPoints, int quantizationAdjustment, Quantized[] splines)
    {
        _startingPoints = startingPoints;
        _quantizationAdjustment = quantizationAdjustment;
        _splines = splines;
    }

    // Splines::Decode for a frame of numPixels pixels (before upsampling).
    public static JxlSplines Read(
        JxlBitReader reader,
        long numPixels,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var decoder = JxlEntropyDecoder.Read(
            reader,
            NumContexts,
            long.MaxValue,
            bytes => budget.Charge(bytes, "spline histograms")
        );
        long numSplines = decoder.ReadHybridUint(NumSplinesContext);
        long maxControlPoints = Math.Min(MaxNumControlPoints, numPixels / MaxNumControlPointsPerPixelRatio);
        if (numSplines > maxControlPoints || numSplines + 1 > maxControlPoints)
        {
            throw new ImageLimitExceededException(
                $"A JPEG XL frame holds {numSplines + 1} splines where it admits {maxControlPoints} control points."
            );
        }

        numSplines++;
        budget.Charge(numSplines * (16 + (4 * 128)), "splines");
        var points = new (long X, long Y)[numSplines];
        long lastX = 0;
        long lastY = 0;
        for (long i = 0; i < numSplines; i++)
        {
            long x = decoder.ReadHybridUint(StartingPositionContext);
            long y = decoder.ReadHybridUint(StartingPositionContext);
            if (i != 0)
            {
                x = UnpackSigned((ulong)x) + lastX;
                y = UnpackSigned((ulong)y) + lastY;
            }

            ValidatePosition(x, y);
            points[i] = (x, y);
            lastX = x;
            lastY = y;
        }

        int adjustment = (int)UnpackSigned(decoder.ReadHybridUint(QuantizationAdjustmentContext));
        var splines = new Quantized[numSplines];
        long numControlPoints = numSplines;
        for (long i = 0; i < numSplines; i++)
        {
            if ((i & 0xFF) == 0xFF)
            {
                JxlCheckpoints.Check(JxlCheckpoint.SplineRead, i, cancellationToken);
            }

            splines[i] = Quantized.Read(decoder, maxControlPoints, ref numControlPoints, budget);
        }

        decoder.CheckFinalState();
        return new JxlSplines(points, adjustment, splines);
    }

    // InitializeDrawCache: the splines dequantised with the base colour correlation and cut into segments, indexed by
    // the rows they reach of an image of xsize x ysize (the upsampled frame's, as libjxl sizes it).
    public void Prepare(
        long xsize,
        long ysize,
        float ytox,
        float ytob,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        ulong totalEstimatedArea = 0;
        var splines = new List<Spline>(_splines.Length);
        for (int i = 0; i < _splines.Length; i++)
        {
            var spline = _splines[i]
                .Dequantize(
                    _startingPoints[i],
                    _quantizationAdjustment,
                    ytox,
                    ytob,
                    (ulong)(xsize * ysize),
                    ref totalEstimatedArea
                );
            for (int k = 1; k < spline.ControlPoints.Count; k++)
            {
                if (spline.ControlPoints[k] == spline.ControlPoints[k - 1])
                {
                    throw new MalformedFileException($"A JPEG XL spline {i} repeats a control point.");
                }
            }

            splines.Add(spline);
        }

        var intermediate = new List<(float X, float Y)>();
        var toDraw = new List<((float X, float Y) Point, float Multiplier)>();
        foreach (var spline in splines)
        {
            JxlCheckpoints.Check(JxlCheckpoint.SplineCurve, 0, cancellationToken);
            intermediate.Clear();
            toDraw.Clear();
            // libjxl sizes these lists by the curve's length alone; the budget follows the longest one, which the
            // lists' capacity keeps.
            Reserve(intermediate, (16L * spline.ControlPoints.Count) + 1, budget);
            DrawCentripetalCatmullRomSpline(spline.ControlPoints, intermediate);
            long bound = EquallySpacedPointBound(intermediate);
            Reserve(toDraw, bound, budget);
            ForEachEquallySpacedPoint(intermediate, toDraw, bound, cancellationToken);
            float arcLength = ((toDraw.Count - 2) * DesiredRenderingDistance) + toDraw[^1].Multiplier;
            if (arcLength <= 0.0f)
            {
                continue;
            }

            SegmentsFromPoints(spline, toDraw, arcLength, xsize, ysize, budget, cancellationToken);
        }

        IndexSegmentsByRow(ysize, budget, cancellationToken);
    }

    // libjxl sorts (row, segment) pairs by row; segments are made in ascending order, so counting the rows and placing
    // each segment in its rows in that order gives the same rows, each in segment order, without the pairs or the sort.
    private void IndexSegmentsByRow(long ysize, JxlDecodeBudget budget, CancellationToken cancellationToken)
    {
        budget.Charge(2 * sizeof(int) * (ysize + 1), "spline segment rows");
        _segmentYStart = new int[ysize + 1];
        for (int s = 0; s < _segments.Count; s++)
        {
            if ((s & 0xFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.SplineSegment, s, cancellationToken);
            }

            for (int y = _segments[s].Y0; y < _segments[s].Y1; y++)
            {
                _segmentYStart[y + 1]++;
            }
        }

        for (long y = 0; y < ysize; y++)
        {
            _segmentYStart[y + 1] += _segmentYStart[y];
        }

        int[] next = (int[])_segmentYStart.Clone();
        _segmentIndices = new int[_segmentRows];
        for (int s = 0; s < _segments.Count; s++)
        {
            if ((s & 0xFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.SplineSegment, s, cancellationToken);
            }

            for (int y = _segments[s].Y0; y < _segments[s].Y1; y++)
            {
                _segmentIndices[next[y]++] = s;
            }
        }
    }

    // SplineStage over rows [0, height) and columns [0, width) of the three planes (width wide).
    public void AddTo(float[][] color, int width, int height, CancellationToken cancellationToken)
    {
        if (_segments.Count == 0)
        {
            return;
        }

        for (int y = 0; y < height && y + 1 < _segmentYStart.Length; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.SplineRow, y, cancellationToken);
            for (int i = _segmentYStart[y]; i < _segmentYStart[y + 1]; i++)
            {
                DrawSegment(_segments[_segmentIndices[i]], y, width, color, y * width);
            }
        }
    }

    private static void DrawSegment(Segment segment, int y, int width, float[][] rows, int row)
    {
        long x = Math.Max(0, LRound(segment.CenterX - segment.MaximumDistance));
        long x1 = Math.Min(width, LRound(segment.CenterX + segment.MaximumDistance) + 1);
        float dy = y - segment.CenterY;
        for (; x < x1; x++)
        {
            float dx = x - segment.CenterX;
            float distance = MathF.Sqrt(MathF.FusedMultiplyAdd(dx, dx, dy * dy));
            float oneDimensionalFactor =
                FastErff(MathF.FusedMultiplyAdd(distance, 0.5f, 0.353553391f) * segment.InvSigma)
                - FastErff(MathF.FusedMultiplyAdd(distance, 0.5f, -0.353553391f) * segment.InvSigma);
            float localIntensity = segment.SigmaOver4TimesIntensity * (oneDimensionalFactor * oneDimensionalFactor);
            for (int c = 0; c < rows.Length; c++)
            {
                ref float sample = ref rows[c][row + x];
                sample = MathF.FusedMultiplyAdd(segment.Color[c], localIntensity, sample);
            }
        }
    }

    private void SegmentsFromPoints(
        Spline spline,
        List<((float X, float Y) Point, float Multiplier)> toDraw,
        float arcLength,
        long xsize,
        long ysize,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        float invArcLength = 1.0f / arcLength;
        int k = 0;
        Span<float> color = stackalloc float[3];
        foreach (var (point, multiplier) in toDraw)
        {
            if ((k & 0xFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.SplineSegment, k, cancellationToken);
            }

            float progress = MathF.Min(1.0f, (k * DesiredRenderingDistance) * invArcLength);
            k++;
            for (int c = 0; c < 3; c++)
            {
                color[c] = ContinuousIdct(spline.ColorDct[c], (32 - 1) * progress);
            }

            float sigma = ContinuousIdct(spline.SigmaDct, (32 - 1) * progress);
            ComputeSegments(point, multiplier, color, sigma, xsize, ysize, budget);
        }
    }

    private void ComputeSegments(
        (float X, float Y) center,
        float intensity,
        ReadOnlySpan<float> color,
        float sigma,
        long xsize,
        long ysize,
        JxlDecodeBudget budget
    )
    {
        if (!(float.IsFinite(sigma) && sigma != 0.0f && float.IsFinite(1.0f / sigma) && float.IsFinite(intensity)))
        {
            return;
        }

        // JXL_HIGH_PRECISION's kDistanceExp.
        const float DistanceExp = 5;
        float maxColor = 0.01f;
        for (int c = 0; c < 3; c++)
        {
            maxColor = MathF.Max(maxColor, MathF.Abs(color[c] * intensity));
        }

        float maximumDistance = (float)Math.Sqrt((-2 * sigma * sigma) * ((Math.Log(0.1) * DistanceExp) - MathF.Log(maxColor)));
        // libjxl indexes every row from y0 to y1; the rows at or past ysize are never drawn, so only the frame's are.
        long y0 = Math.Max(LRound(center.Y - maximumDistance), 0);
        long y1 = Math.Max(y0, Math.Min(LRound(center.Y + maximumDistance), ysize - 1) + 1);
        budget.Charge(SegmentBytes + ((y1 - y0) * sizeof(int)), "spline segments");
        // DrawSegment's columns; 16 more stand for what a row costs however few it draws.
        long x0 = Math.Max(0, LRound(center.X - maximumDistance));
        long x1 = Math.Max(x0, Math.Min(xsize, LRound(center.X + maximumDistance) + 1));
        budget.ChargeWork(long.CreateSaturating((Int128)(y1 - y0) * (x1 - x0 + 16)), "splines");
        _segmentRows += y1 - y0;
        _segments.Add(
            new Segment(
                center.X,
                center.Y,
                [color[0], color[1], color[2]],
                1.0f / sigma,
                .25f * sigma * intensity,
                maximumDistance,
                (int)y0,
                (int)y1
            )
        );
    }

    // ContinuousIDCT: lane j of eight sums the products of coefficients j, j + 8, j + 16 and j + 24; the lanes are then
    // added as AVX2's SumOfLanes adds them.
    private static float ContinuousIdct(float[] dct, float t)
    {
        Span<float> lanes = stackalloc float[8];
        float tandhalf = t + 0.5f;
        for (int i = 0; i < 32; i++)
        {
            float cosArg = (float)(Math.PI / 32 * i) * tandhalf;
            float localRes = dct[i] * FastCosf(cosArg);
            lanes[i & 7] = MathF.FusedMultiplyAdd(Sqrt2, localRes, lanes[i & 7]);
        }

        return ((lanes[0] + lanes[4]) + (lanes[1] + lanes[5])) + ((lanes[2] + lanes[6]) + (lanes[3] + lanes[7]));
    }

    private static float FastCosf(float x)
    {
        const float Pi2 = (float)(Math.PI * 2.0f);
        const float Pi2Inv = (float)(0.5f / Math.PI);
        float npi2 = MathF.Floor(x * Pi2Inv) * Pi2;
        float xmodpi2 = x - npi2;
        float xPi = MathF.Min(xmodpi2, Pi2 - xmodpi2);
        bool abovePihalf = xPi >= (float)(Math.PI / 2.0f);
        float xPihalf = abovePihalf ? Pi - xPi : xPi;
        float xs = xPihalf * 0.25f;
        float x2 = xs * xs;
        float x4 = x2 * x2;
        float cosxPrescaling = MathF.FusedMultiplyAdd(x4, 0.06960438f, MathF.FusedMultiplyAdd(x2, -0.84087373f, 1.68179268f));
        float cosxScale1 = MathF.FusedMultiplyAdd(cosxPrescaling, cosxPrescaling, -1.414213562f);
        float cosxScale2 = MathF.FusedMultiplyAdd(cosxScale1, cosxScale1, -1);
        return abovePihalf ? -cosxScale2 : cosxScale2;
    }

    private static float FastErff(float x)
    {
        float absx = MathF.Abs(x);
        float denom1 = MathF.FusedMultiplyAdd(absx, 7.77394369e-02f, 2.05260015e-04f);
        float denom2 = MathF.FusedMultiplyAdd(denom1, absx, 2.32120216e-01f);
        float denom3 = MathF.FusedMultiplyAdd(denom2, absx, 2.77820801e-01f);
        float denom4 = MathF.FusedMultiplyAdd(denom3, absx, 1.0f);
        float denom5 = denom4 * denom4;
        float invDenom5 = 1.0f / denom5;
        float result = MathF.FusedMultiplyAdd(-invDenom5, invDenom5, 1.0f);
        return x <= 0 ? -result : result;
    }

    private static void DrawCentripetalCatmullRomSpline(List<(float X, float Y)> controlPoints, List<(float X, float Y)> result)
    {
        if (controlPoints.Count == 0)
        {
            return;
        }

        if (controlPoints.Count == 1)
        {
            result.Add(controlPoints[0]);
            return;
        }

        const int NumPoints = 16;
        var points = new List<(float X, float Y)>(controlPoints.Count + 2);
        var first = controlPoints[0];
        var second = controlPoints[1];
        points.Add((first.X + (first.X - second.X), first.Y + (first.Y - second.Y)));
        points.AddRange(controlPoints);
        var last = points[^1];
        var beforeLast = points[^2];
        points.Add((last.X + (last.X - beforeLast.X), last.Y + (last.Y - beforeLast.Y)));
        Span<float> d = stackalloc float[3];
        Span<float> t = stackalloc float[4];
        Span<float> ax = stackalloc float[3];
        Span<float> ay = stackalloc float[3];
        Span<float> bx = stackalloc float[2];
        Span<float> by = stackalloc float[2];
        for (int start = 0; start < points.Count - 3; start++)
        {
            result.Add(points[start + 1]);
            t[0] = 0;
            for (int k = 0; k < 3; k++)
            {
                var p = points[start + k];
                var q = points[start + k + 1];
                d[k] = MathF.Sqrt(Hypot(q.X - p.X, q.Y - p.Y));
                t[k + 1] = t[k] + d[k];
            }

            for (int i = 1; i < NumPoints; i++)
            {
                float tt = d[0] + (((float)i / NumPoints) * d[1]);
                for (int k = 0; k < 3; k++)
                {
                    var p = points[start + k];
                    var q = points[start + k + 1];
                    float f = (tt - t[k]) / d[k];
                    ax[k] = p.X + (f * (q.X - p.X));
                    ay[k] = p.Y + (f * (q.Y - p.Y));
                }

                for (int k = 0; k < 2; k++)
                {
                    float f = (tt - t[k]) / (d[k] + d[k + 1]);
                    bx[k] = ax[k] + (f * (ax[k + 1] - ax[k]));
                    by[k] = ay[k] + (f * (ay[k + 1] - ay[k]));
                }

                float g = (tt - t[1]) / d[1];
                result.Add((bx[0] + (g * (bx[1] - bx[0])), by[0] + (g * (by[1] - by[0]))));
            }
        }

        result.Add(points[^2]);
    }

    // glibc's hypotf: the double result rounded once.
    private static float Hypot(float x, float y) => (float)Math.Sqrt(((double)x * x) + ((double)y * y));

    // At least as many points as ForEachEquallySpacedPoint gives for the polyline: one per DesiredRenderingDistance of
    // its length with 1% for float steps a little short, the first and last, and one per vertex.
    private static long EquallySpacedPointBound(List<(float X, float Y)> points)
    {
        double length = 0;
        for (int i = 1; i < points.Count; i++)
        {
            double dx = points[i].X - (double)points[i - 1].X;
            double dy = points[i].Y - (double)points[i - 1].Y;
            length += Math.Sqrt((dx * dx) + (dy * dy));
        }

        double bound = (length * 1.01 / DesiredRenderingDistance) + points.Count + 16;
        return double.IsFinite(bound) && bound < Array.MaxLength ? (long)bound : Array.MaxLength;
    }

    // Charges the list's growth to count elements, then gives it exactly that capacity, so what it holds stays charged.
    private static void Reserve<T>(List<T> list, long count, JxlDecodeBudget budget)
    {
        if (count > list.Capacity)
        {
            budget.Charge((count - list.Capacity) * System.Runtime.CompilerServices.Unsafe.SizeOf<T>(), "spline points");
            list.Capacity = (int)count;
        }
    }

    private static void ForEachEquallySpacedPoint(
        List<(float X, float Y)> points,
        List<((float X, float Y) Point, float Multiplier)> output,
        long bound,
        CancellationToken cancellationToken
    )
    {
        var current = points[0];
        output.Add((current, DesiredRenderingDistance));
        int next = 0;
        while (next < points.Count)
        {
            if ((output.Count & 0xFFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.SplinePoint, output.Count, cancellationToken);
            }

            // A step that float rounding shortens to nothing would add points forever; libjxl has no such stop.
            if (output.Count >= bound - 1)
            {
                throw new ImageLimitExceededException(
                    $"A JPEG XL spline yields more than the {bound} points its length allows, its coordinates past float precision."
                );
            }

            var previous = current;
            float arclengthFromPrevious = 0.0f;
            while (true)
            {
                if (next == points.Count)
                {
                    output.Add((previous, arclengthFromPrevious));
                    return;
                }

                var target = points[next];
                float vx = target.X - previous.X;
                float vy = target.Y - previous.Y;
                float arclengthToNext = MathF.Sqrt((vx * vx) + (vy * vy));
                if (arclengthFromPrevious + arclengthToNext >= DesiredRenderingDistance)
                {
                    float f = (DesiredRenderingDistance - arclengthFromPrevious) / arclengthToNext;
                    current = (previous.X + (f * vx), previous.Y + (f * vy));
                    output.Add((current, DesiredRenderingDistance));
                    break;
                }

                arclengthFromPrevious += arclengthToNext;
                previous = target;
                next++;
            }
        }
    }

    private static long LRound(float value) => (long)MathF.Round(value, MidpointRounding.AwayFromZero);

    private static long UnpackSigned(ulong value) => (long)(value >> 1) ^ -(long)(value & 1);

    private static void ValidatePosition(long x, long y)
    {
        const long Limit = 1L << 23;
        if (x >= Limit || x <= -Limit || y >= Limit || y <= -Limit)
        {
            throw new MalformedFileException("A JPEG XL spline's coordinates are out of bounds.");
        }
    }

    private static void ValidatePosition(float x, float y)
    {
        const float Limit = 1 << 23;
        if (x >= Limit || x <= -Limit || y >= Limit || y <= -Limit)
        {
            throw new MalformedFileException("A JPEG XL spline's coordinates are out of bounds.");
        }
    }

    private static float AdjustedQuantInverse(int adjustment) =>
        adjustment >= 0 ? 1.0f / (1.0f + (.125f * adjustment)) : 1.0f - (.125f * adjustment);

    private sealed record Spline(List<(float X, float Y)> ControlPoints, float[][] ColorDct, float[] SigmaDct);

    // SplineSegment.
    private sealed record Segment(
        float CenterX,
        float CenterY,
        float[] Color,
        float InvSigma,
        float SigmaOver4TimesIntensity,
        float MaximumDistance,
        int Y0,
        int Y1
    );

    // QuantizedSpline: delta-of-delta control points and the quantised colour and sigma DCTs.
    private sealed class Quantized(long[] controlPoints, int[][] colorDct, int[] sigmaDct)
    {
        public static Quantized Read(
            JxlEntropyDecoder decoder,
            long maxControlPoints,
            ref long totalControlPoints,
            JxlDecodeBudget budget
        )
        {
            long count = decoder.ReadHybridUint(NumControlPointsContext);
            if (count > maxControlPoints)
            {
                throw TooManyControlPoints(count, maxControlPoints);
            }

            totalControlPoints += count;
            if (totalControlPoints > maxControlPoints)
            {
                throw TooManyControlPoints(totalControlPoints, maxControlPoints);
            }

            const long DeltaLimit = 1L << 30;
            long[] points = budget.Allocate<long>(2 * count, "spline control points");
            for (long i = 0; i < 2 * count; i++)
            {
                long delta = UnpackSigned(decoder.ReadHybridUint(ControlPointsContext));
                if (delta >= DeltaLimit || delta <= -DeltaLimit)
                {
                    throw new MalformedFileException("A JPEG XL spline's delta-delta is out of bounds.");
                }

                points[i] = delta;
            }

            int[][] colorDct = [ReadDct(decoder), ReadDct(decoder), ReadDct(decoder)];
            return new Quantized(points, colorDct, ReadDct(decoder));
        }

        // QuantizedSpline::Dequantize.
        public Spline Dequantize(
            (long X, long Y) startingPoint,
            int adjustment,
            float ytox,
            float ytob,
            ulong imageSize,
            ref ulong totalEstimatedArea
        )
        {
            ulong areaLimit = Math.Min((1024 * imageSize) + (1UL << 32), 1UL << 42);
            var points = new List<(float X, float Y)>((controlPoints.Length / 2) + 1);
            float px = MathF.Round(startingPoint.X, MidpointRounding.AwayFromZero);
            float py = MathF.Round(startingPoint.Y, MidpointRounding.AwayFromZero);
            ValidatePosition(px, py);
            long currentX = (int)px;
            long currentY = (int)py;
            points.Add((currentX, currentY));
            long currentDeltaX = 0;
            long currentDeltaY = 0;
            ulong manhattanDistance = 0;
            for (int i = 0; i < controlPoints.Length; i += 2)
            {
                currentDeltaX += controlPoints[i];
                currentDeltaY += controlPoints[i + 1];
                manhattanDistance += (ulong)(Math.Abs(currentDeltaX) + Math.Abs(currentDeltaY));
                if (manhattanDistance > areaLimit)
                {
                    throw new ImageLimitExceededException(
                        $"A JPEG XL spline reaches a Manhattan distance of {manhattanDistance} past {areaLimit}."
                    );
                }

                ValidatePosition(currentDeltaX, currentDeltaY);
                currentX += currentDeltaX;
                currentY += currentDeltaY;
                ValidatePosition(currentX, currentY);
                points.Add((currentX, currentY));
            }

            float invQuant = AdjustedQuantInverse(adjustment);
            float[][] color = [new float[32], new float[32], new float[32]];
            for (int c = 0; c < 3; c++)
            {
                for (int i = 0; i < 32; i++)
                {
                    float invDctFactor = i == 0 ? Sqrt05 : 1.0f;
                    color[c][i] = colorDct[c][i] * invDctFactor * ChannelWeight[c] * invQuant;
                }
            }

            for (int i = 0; i < 32; i++)
            {
                color[0][i] += ytox * color[1][i];
                color[2][i] += ytob * color[1][i];
            }

            ulong widthEstimate = 0;
            Span<ulong> colorSum = stackalloc ulong[3];
            for (int c = 0; c < 3; c++)
            {
                for (int i = 0; i < 32; i++)
                {
                    colorSum[c] += (ulong)MathF.Ceiling(invQuant * Math.Abs((float)colorDct[c][i]));
                }
            }

            colorSum[0] += (ulong)MathF.Ceiling(MathF.Abs(ytox)) * colorSum[1];
            colorSum[2] += (ulong)MathF.Ceiling(MathF.Abs(ytob)) * colorSum[1];
            ulong maxColor = Math.Max(colorSum[1], Math.Max(colorSum[0], colorSum[2]));
            ulong logColor = Math.Max(1UL, CeilLog2Nonzero(1 + maxColor));
            float weightLimit = MathF.Ceiling(MathF.Sqrt(((float)areaLimit / logColor) / Math.Max(1UL, manhattanDistance)));
            float[] sigma = new float[32];
            for (int i = 0; i < 32; i++)
            {
                float invDctFactor = i == 0 ? Sqrt05 : 1.0f;
                sigma[i] = sigmaDct[i] * invDctFactor * ChannelWeight[3] * invQuant;
                float weightF = MathF.Ceiling(invQuant * Math.Abs((float)sigmaDct[i]));
                ulong weight = (ulong)MathF.Min(weightLimit, MathF.Max(1.0f, weightF));
                widthEstimate += weight * weight * logColor;
            }

            totalEstimatedArea += widthEstimate * manhattanDistance;
            if (totalEstimatedArea > areaLimit)
            {
                throw new ImageLimitExceededException(
                    $"The JPEG XL splines reach an estimated area of {totalEstimatedArea} past {areaLimit}."
                );
            }

            return new Spline(points, color, sigma);
        }

        private static int[] ReadDct(JxlEntropyDecoder decoder)
        {
            int[] dct = new int[32];
            for (int i = 0; i < 32; i++)
            {
                uint value = decoder.ReadHybridUint(DctContext);
                dct[i] = (int)(value >> 1) ^ -(int)(value & 1);
                if (dct[i] == int.MinValue)
                {
                    throw new MalformedFileException("A JPEG XL spline DCT holds the weird number.");
                }
            }

            return dct;
        }

        private static ulong CeilLog2Nonzero(ulong x) =>
            x == 1 ? 0UL : (ulong)(64 - System.Numerics.BitOperations.LeadingZeroCount(x - 1));

        private static ImageLimitExceededException TooManyControlPoints(long count, long limit) =>
            new($"A JPEG XL frame holds {count} spline control points where it admits {limit}.");
    }
}
