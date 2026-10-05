using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Vector;

// A flattened boundary polyline. Closed subpaths (rectangle/ellipse) enclose a fill region; open subpaths
// (lines) are stroke-only. Points are in whatever space the caller flattened into.
internal sealed class Subpath
{
    public required List<PointD> Points { get; init; }
    public required bool Closed { get; init; }
}

// Flattens ShapeGeometry to boundary polylines (doc 07 §Vector rasterization). The tessellation formula is
// S4's proven ChordError bound (Selections/CellRasterizer), reused here. The chord error is 0.05px — well
// inside the doc's <=0.2px ceiling; the tighter bound keeps the inscribed-polygon area deficit under the
// 0.2%-of-pi-r-squared analytic-coverage tolerance (a 0.2px inscribed circle under-fills by ~0.26%).
internal static class GeometryFlattener
{
    public const double ChordError = 0.05;

    public static List<Subpath> Flatten(ShapeGeometry geometry) =>
        geometry switch
        {
            RectangleGeometry r => new() { RectSubpath(r) },
            EllipseGeometry e => new() { EllipseSubpath(e.Rect) },
            LineGeometry l => new()
            {
                new Subpath
                {
                    Points = new List<PointD> { l.Start, l.End },
                    Closed = false,
                },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(geometry)),
        };

    private static Subpath RectSubpath(RectangleGeometry r)
    {
        var b = r.Rect;
        double x = b.X,
            y = b.Y,
            w = b.Width,
            h = b.Height;
        double radius = Math.Min(r.CornerRadius, Math.Min(w, h) / 2.0);
        var pts = new List<PointD>();
        if (radius <= 1e-6)
        {
            pts.Add(new PointD(x, y));
            pts.Add(new PointD(x + w, y));
            pts.Add(new PointD(x + w, y + h));
            pts.Add(new PointD(x, y + h));
        }
        else
        {
            double rr = radius;
            // Walk clockwise (screen space): TR arc, right edge, BR arc, bottom edge, BL arc, left edge,
            // TL arc, top edge (implicit closing segment).
            AddArc(pts, x + w - rr, y + rr, rr, -Math.PI / 2, 0); // top-right
            AddArc(pts, x + w - rr, y + h - rr, rr, 0, Math.PI / 2); // bottom-right
            AddArc(pts, x + rr, y + h - rr, rr, Math.PI / 2, Math.PI); // bottom-left
            AddArc(pts, x + rr, y + rr, rr, Math.PI, 3 * Math.PI / 2); // top-left
        }
        return new Subpath { Points = pts, Closed = true };
    }

    private static Subpath EllipseSubpath(RectD b)
    {
        double rx = b.Width / 2,
            ry = b.Height / 2,
            cx = b.X + rx,
            cy = b.Y + ry,
            rmax = Math.Max(rx, ry);
        int n = Math.Max(
            8,
            (int)Math.Ceiling(Math.PI / Math.Acos(Math.Max(1e-9, 1 - (ChordError / rmax))))
        );
        var pts = new List<PointD>(n);
        for (int i = 0; i < n; i++)
        {
            double a = 2 * Math.PI * i / n;
            pts.Add(new PointD(cx + (rx * Math.Cos(a)), cy + (ry * Math.Sin(a))));
        }
        return new Subpath { Points = pts, Closed = true };
    }

    private static void AddArc(
        List<PointD> pts,
        double cx,
        double cy,
        double r,
        double a0,
        double a1
    )
    {
        double sweep = a1 - a0;
        double dMax = 2 * Math.Acos(Math.Max(1e-9, 1 - (ChordError / r)));
        int seg = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / dMax));
        for (int i = 0; i <= seg; i++)
        {
            double a = a0 + sweep * i / seg;
            pts.Add(new PointD(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
        }
    }
}

// Builds a stroke as a union of convex fill pieces (segment quads, round-join discs, arrowheads), all wound
// clockwise so the analytic rasterizer's nonzero rule unions them without seams and tolerates the self-
// intersection that offset outlines produce at small radii / sharp arrow joins (doc 07 §Vector rasterization).
// Named ShapeStrokeBuilder to avoid a simple-name clash with Ops.Paint.StrokeBuilder (the paint pipeline).
internal static class ShapeStrokeBuilder
{
    private const int DiscChordSegments = 24; // round-join disc tessellation (radius = stroke half-width)

    // Stroke a closed rectangle/ellipse subpath, honoring alignment (offset centerline) and dashing.
    public static void AddClosedStroke(
        List<Edge> outEdges,
        Subpath subpath,
        double width,
        StrokeAlignment alignment,
        ImmutableArray<double> dash,
        double dashOffset
    )
    {
        double half = width / 2.0;
        double delta = alignment switch
        {
            StrokeAlignment.Inside => -half,
            StrokeAlignment.Outside => half,
            _ => 0.0,
        };
        var centerline =
            Math.Abs(delta) < 1e-9 ? subpath.Points : OffsetClosed(subpath.Points, delta);
        StrokePathWithDash(outEdges, centerline, closed: true, half, dash, dashOffset);
    }

    // Stroke a line with its arrowheads welded to the ends (open path, butt caps, always centered).
    public static void AddLineStroke(
        List<Edge> outEdges,
        PointD start,
        PointD end,
        ArrowheadSpec startCap,
        ArrowheadSpec endCap,
        double width,
        ImmutableArray<double> dash,
        double dashOffset
    )
    {
        double half = width / 2.0;
        double dx = end.X - start.X,
            dy = end.Y - start.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9)
            return;
        double ux = dx / len,
            uy = dy / len; // start -> end unit
        double px = -uy,
            py = ux; // perpendicular unit

        var shaftStart = start;
        var shaftEnd = end;
        // Triangle heads consume the end segment; the shaft stops at the arrowhead base.
        if (startCap.Kind == ArrowheadKind.Triangle)
            shaftStart = Advance(start, ux, uy, startCap.LengthFactor * width);
        if (endCap.Kind == ArrowheadKind.Triangle)
            shaftEnd = Advance(end, -ux, -uy, endCap.LengthFactor * width);

        StrokePathWithDash(
            outEdges,
            new List<PointD> { shaftStart, shaftEnd },
            closed: false,
            half,
            dash,
            dashOffset
        );

        AddArrowhead(outEdges, start, -ux, -uy, px, py, startCap, width, half);
        AddArrowhead(outEdges, end, ux, uy, px, py, endCap, width, half);
    }

    // tip is the endpoint; (ox,oy) points outward (away from the shaft); (px,py) is perpendicular.
    private static void AddArrowhead(
        List<Edge> outEdges,
        PointD tip,
        double ox,
        double oy,
        double px,
        double py,
        ArrowheadSpec spec,
        double width,
        double half
    )
    {
        if (spec.Kind == ArrowheadKind.None)
            return;
        double lenF = spec.LengthFactor * width;
        double halfW = spec.WidthFactor * width / 2.0;
        // Base sits back toward the shaft (opposite the outward direction).
        var baseCenter = new PointD(tip.X - ox * lenF, tip.Y - oy * lenF);
        var b1 = new PointD(baseCenter.X + px * halfW, baseCenter.Y + py * halfW);
        var b2 = new PointD(baseCenter.X - px * halfW, baseCenter.Y - py * halfW);
        if (spec.Kind == ArrowheadKind.Triangle)
        {
            EmitClosedCw(outEdges, new List<PointD> { tip, b1, b2 });
        }
        else // Open: two barbs from the tip back to the base corners, stroked with the stroke width.
        {
            StrokePolyline(outEdges, new List<PointD> { b1, tip, b2 }, closed: false, half);
        }
    }

    private static void StrokePathWithDash(
        List<Edge> outEdges,
        List<PointD> centerline,
        bool closed,
        double half,
        ImmutableArray<double> dash,
        double dashOffset
    )
    {
        if (dash.IsDefaultOrEmpty || DashTotal(dash) <= 1e-9)
        {
            StrokePolyline(outEdges, centerline, closed, half);
            return;
        }
        var walk = new List<PointD>(centerline);
        if (closed && centerline.Count > 0)
            walk.Add(centerline[0]); // walk the closing edge
        foreach (var dashRun in DashPolylines(walk, dash, dashOffset))
            StrokePolyline(outEdges, dashRun, closed: false, half);
    }

    // Emits segment quads plus round-join discs at interior vertices (all vertices when closed); open ends
    // stay butt-capped (no disc).
    private static void StrokePolyline(
        List<Edge> outEdges,
        List<PointD> pts,
        bool closed,
        double half
    )
    {
        int n = pts.Count;
        if (n < 2 || half <= 0)
            return;
        int segCount = closed ? n : n - 1;
        for (int i = 0; i < segCount; i++)
            AddSegmentQuad(outEdges, pts[i], pts[(i + 1) % n], half);
        int jStart = closed ? 0 : 1;
        int jEnd = closed ? n : n - 1;
        for (int i = jStart; i < jEnd; i++)
            AddDisc(outEdges, pts[i], half);
    }

    private static void AddSegmentQuad(List<Edge> outEdges, PointD a, PointD b, double half)
    {
        double dx = b.X - a.X,
            dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9)
            return;
        double nx = -dy / len * half,
            ny = dx / len * half;
        EmitClosedCw(
            outEdges,
            new List<PointD>
            {
                new(a.X + nx, a.Y + ny),
                new(b.X + nx, b.Y + ny),
                new(b.X - nx, b.Y - ny),
                new(a.X - nx, a.Y - ny),
            }
        );
    }

    private static void AddDisc(List<Edge> outEdges, PointD c, double r)
    {
        if (r <= 0)
            return;
        var pts = new List<PointD>(DiscChordSegments);
        for (int i = 0; i < DiscChordSegments; i++)
        {
            double a = 2 * Math.PI * i / DiscChordSegments;
            pts.Add(new PointD(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)));
        }
        EmitClosedCw(outEdges, pts);
    }

    // Emits a closed polygon as edges, forcing clockwise (negative screen-space signed area) so every piece
    // shares one winding sign and the nonzero union never cancels.
    private static void EmitClosedCw(List<Edge> outEdges, List<PointD> pts)
    {
        if (pts.Count < 3)
        {
            for (int i = 0; i < pts.Count; i++)
                outEdges.Add(new Edge(pts[i], pts[(i + 1) % pts.Count]));
            return;
        }
        if (SignedArea(pts) > 0)
            pts.Reverse();
        for (int i = 0; i < pts.Count; i++)
            outEdges.Add(new Edge(pts[i], pts[(i + 1) % pts.Count]));
    }

    // Miter-offsets a closed convex polygon by delta along the outward edge normals. Exact for rectangle
    // corners; round-join discs cover any residual gap at tessellated curves.
    private static List<PointD> OffsetClosed(List<PointD> pts, double delta)
    {
        int n = pts.Count;
        double sign = SignedArea(pts) > 0 ? 1.0 : -1.0;
        var nx = new double[n];
        var ny = new double[n];
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % n];
            double dx = b.X - a.X,
                dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-12)
            {
                nx[i] = 0;
                ny[i] = 0;
                continue;
            }
            nx[i] = sign * (dy / len);
            ny[i] = sign * (-dx / len);
        }
        var res = new List<PointD>(n);
        for (int i = 0; i < n; i++)
        {
            int prev = (i - 1 + n) % n;
            double ax = nx[prev],
                ay = ny[prev],
                bx = nx[i],
                by = ny[i];
            double dot = ax * bx + ay * by;
            double denom = 1.0 + dot;
            double ox,
                oy;
            if (denom < 1e-6)
            {
                ox = bx;
                oy = by; // near reversal: fall back to the outgoing edge normal
            }
            else
            {
                ox = (ax + bx) / denom;
                oy = (ay + by) / denom;
            }
            res.Add(new PointD(pts[i].X + delta * ox, pts[i].Y + delta * oy));
        }
        return res;
    }

    // Walks `path` in the arc-length domain, returning the "on" spans of the dash pattern (each a polyline
    // of >=2 points). The pattern alternates on/off starting with dash[0]; dashOffset shifts the phase.
    private static List<List<PointD>> DashPolylines(
        List<PointD> path,
        ImmutableArray<double> dash,
        double dashOffset
    )
    {
        var result = new List<List<PointD>>();
        double patternLen = DashTotal(dash);
        int m = dash.Length;

        double phase = ((dashOffset % patternLen) + patternLen) % patternLen;
        int di = 0;
        while (phase >= dash[di])
        {
            phase -= dash[di];
            di = (di + 1) % m;
        }
        double rem = dash[di] - phase;
        bool on = di % 2 == 0;

        List<PointD>? current = on ? new List<PointD> { path[0] } : null;
        for (int s = 0; s < path.Count - 1; s++)
        {
            var a = path[s];
            var b = path[s + 1];
            double dx = b.X - a.X,
                dy = b.Y - a.Y;
            double segLen = Math.Sqrt(dx * dx + dy * dy);
            if (segLen < 1e-12)
                continue;
            double ux = dx / segLen,
                uy = dy / segLen;
            double pos = 0;
            while (segLen - pos > 1e-9)
            {
                double step = Math.Min(segLen - pos, rem);
                pos += step;
                rem -= step;
                var here = new PointD(a.X + ux * pos, a.Y + uy * pos);
                if (on)
                    current!.Add(here);
                if (rem <= 1e-9)
                {
                    if (on && current!.Count >= 2)
                        result.Add(current);
                    di = (di + 1) % m;
                    rem = dash[di];
                    on = !on;
                    current = on ? new List<PointD> { here } : null;
                }
            }
        }
        if (on && current is { Count: >= 2 })
            result.Add(current);
        return result;
    }

    private static double DashTotal(ImmutableArray<double> dash)
    {
        double sum = 0;
        for (int i = 0; i < dash.Length; i++)
            sum += Math.Max(0, dash[i]);
        return sum;
    }

    private static PointD Advance(PointD p, double ux, double uy, double d) =>
        new(p.X + ux * d, p.Y + uy * d);

    private static double SignedArea(List<PointD> pts)
    {
        double sum = 0;
        int n = pts.Count;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % n];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum * 0.5;
    }
}
