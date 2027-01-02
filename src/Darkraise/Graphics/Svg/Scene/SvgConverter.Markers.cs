// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/marker.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

internal sealed partial class SvgConverter
{
    private bool HasMarkers(SvgNode node) =>
        !node.Ancestors.Any(outer => outer.Name == "clipPath")
        && (FindMarker(node, "marker-start") ?? FindMarker(node, "marker-mid") ?? FindMarker(node, "marker-end")) is not null;

    private SvgNode? FindMarker(SvgNode node, string attribute) =>
        node.Find(attribute) is { } owner && _tree.TryFind(owner.GetUrl(attribute), out SvgNode? marker) ? marker : null;

    private void AddMarkers(SvgNode node, GraphicsPath path, State state, SvgGroup parent)
    {
        // Seven numbers for each vertex, which are kept while the markers in the markers are made.
        _work.AddNumbers(path.Verbs.Length * 7L);
        List<Vertex> vertices = GetVertices(path);
        AddMarker(node, FindMarker(node, "marker-start"), vertices, 0, 1, state, parent);
        AddMarker(node, FindMarker(node, "marker-mid"), vertices, 1, vertices.Count - 1, state, parent);
        AddMarker(node, FindMarker(node, "marker-end"), vertices, vertices.Count - 1, vertices.Count, state, parent);
    }

    private void AddMarker(
        SvgNode shape,
        SvgNode? marker,
        List<Vertex> vertices,
        int first,
        int end,
        State state,
        SvgGroup parent
    )
    {
        if (marker is not { Name: "marker" } || state.Markers.Contains(marker))
            return;
        _work.Charge(marker.Length);
        double scale = marker.Get("markerUnits") == "userSpaceOnUse" ? 1 : FindLength(shape, "stroke-width", state, 1);
        var area = new RectD(
            GetLength(marker, "refX", state),
            GetLength(marker, "refY", state),
            GetLength(marker, "markerWidth", state, SvgLength.Of(3)),
            GetLength(marker, "markerHeight", state, SvgLength.Of(3))
        );
        if (!(scale > 0) || !area.HasArea())
            return;
        SvgViewBox? view = marker.ViewBox;
        SvgClip? clip = marker.Get("overflow") is null or "hidden" or "scroll"
            ? CreateClip(view?.Area ?? new RectD(0, 0, area.Width, area.Height))
            : null;
        (double Angle, bool IsAuto, bool IsReversed) orient = marker.Get("orient") switch
        {
            "auto" => (0, true, false),
            "auto-start-reverse" => (0, true, true),
            { } text => (ParseAngle(text), false, false),
            null => (0, false, false),
        };
        State inner = state with { Markers = [.. state.Markers, marker] };
        for (int i = first; i < end; i++)
        {
            // Where a contour is closed there is no vertex of its own, except at the end of the path.
            if (vertices[i].Kind == PathVerb.Close && i != vertices.Count - 1)
                continue;
            if (vertices[i].Kind == PathVerb.Move && i == vertices.Count - 1 && i > 0)
                continue;
            Enter();
            double angle = orient.IsAuto ? GetAngle(vertices, i) : orient.Angle * Math.PI / 180;
            if (orient.IsReversed && i == 0)
                angle += Math.PI;
            Matrix3x2D place = Matrix3x2D.Translation(vertices[i].At.X, vertices[i].At.Y) * Matrix3x2D.Rotation(angle);
            (double x, double y) = view is { } box
                ? SvgTransforms.GetScale(box.FitInto(area.Width * scale, area.Height * scale))
                : (scale, scale);
            place = place * Matrix3x2D.Scale(x, y) * Matrix3x2D.Translation(-area.X, -area.Y);
            var group = new SvgGroup
            {
                Transform = place,
                RootTransform = parent.RootTransform * place,
                Clip = clip,
            };
            AddChildren(marker, inner, group);
            group.Measure();
            if (group.Children.Count > 0)
                parent.Children.Add(group);
            _depth--;
        }
    }

    private static double ParseAngle(string text)
    {
        var reader = new SvgReader(text);
        return reader.TryReadAngle(out double degrees) && reader.IsDone() ? degrees : 0;
    }

    private static List<Vertex> GetVertices(GraphicsPath path)
    {
        var vertices = new List<Vertex>(path.Verbs.Length);
        ReadOnlySpan<PointD> points = path.Points;
        int next = 0;
        PointD at = default,
            start = default;
        foreach (PathVerb verb in path.Verbs)
        {
            switch (verb)
            {
                case PathVerb.Move:
                    start = points[next];
                    vertices.Add(new Vertex(verb, start, start, start));
                    break;
                case PathVerb.Line:
                    vertices.Add(new Vertex(verb, at, points[next], points[next]));
                    break;
                case PathVerb.Quadratic:
                    PointD control = points[next],
                        to = points[next + 1];
                    vertices.Add(new Vertex(PathVerb.Cubic, TwoThirds(at, control), TwoThirds(to, control), to));
                    break;
                case PathVerb.Cubic:
                    vertices.Add(new Vertex(verb, points[next], points[next + 1], points[next + 2]));
                    break;
                default:
                    vertices.Add(new Vertex(verb, at, start, start));
                    break;
            }

            next += verb switch
            {
                PathVerb.Cubic => 3,
                PathVerb.Quadratic => 2,
                PathVerb.Close => 0,
                _ => 1,
            };
            at = vertices[^1].At;
        }

        return vertices;

        static PointD TwoThirds(PointD from, PointD to) => new((from.X + (2 * to.X)) / 3, (from.Y + (2 * to.Y)) / 3);
    }

    // The direction of a marker in radians: along the path at its ends, halfway between both directions elsewhere.
    private static double GetAngle(List<Vertex> path, int index)
    {
        Vertex at = path[index];
        PointD before = index > 0 ? path[index - 1].At : at.At;
        if (index == 0)
        {
            return path[1].Kind switch
            {
                PathVerb.Line => Direction(at.At, path[1].At),
                PathVerb.Cubic => Direction(at.At, IsSame(at.At, path[1].First) ? path[1].At : path[1].First),
                _ => 0,
            };
        }

        if (index == path.Count - 1)
        {
            switch (at.Kind)
            {
                case PathVerb.Line:
                    return Direction(before, at.At);
                case PathVerb.Cubic:
                    return Direction(IsSame(at.Second, at.At) ? at.First : at.Second, at.At);
            }

            // The path is closed: its last vertex is its first, met by the closing line.
            Vertex last = path[index - 1];
            return last.Kind switch
            {
                PathVerb.Line => Direction(last.At, at.At),
                PathVerb.Cubic => Between(last.At, last.Second, last.At, at.At, at.At),
                _ => 0,
            };
        }

        Vertex next = path[index + 1];
        switch (at.Kind, next.Kind)
        {
            case (PathVerb.Move, PathVerb.Line):
                return Direction(at.At, next.At);
            case (PathVerb.Move, PathVerb.Cubic):
                return Direction(at.At, next.First);
            case (PathVerb.Line, PathVerb.Line or PathVerb.Close):
                return Middle(before, at.At, at.At, next.At);
            case (PathVerb.Cubic, PathVerb.Cubic):
                return Between(before, at.Second, at.At, next.First, next.At);
            case (PathVerb.Line, PathVerb.Cubic):
                return Between(before, before, at.At, next.First, next.At);
            case (PathVerb.Cubic, PathVerb.Line):
                return Between(before, at.Second, at.At, next.At, next.At);
            case (PathVerb.Line, PathVerb.Move):
                return Direction(before, at.At);
            case (PathVerb.Cubic, PathVerb.Move):
                return Direction(IsSame(at.At, at.Second) ? before : at.Second, at.At);
            case (PathVerb.Move or PathVerb.Cubic, PathVerb.Close):
                return Direction(before, next.At);
            default:
                return 0;
        }
    }

    private static bool IsSame(PointD a, PointD b) => Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6;

    private static double Between(PointD before, PointD controlIn, PointD at, PointD controlOut, PointD after) =>
        IsSame(controlIn, at) ? Middle(before, at, at, controlOut)
        : IsSame(at, controlOut) ? Middle(controlIn, at, at, after)
        : Middle(controlIn, at, at, controlOut);

    private static double Direction(PointD from, PointD to) => Middle(from, to, from, to);

    private static double Middle(PointD inFrom, PointD inTo, PointD outFrom, PointD outTo)
    {
        double into = Turn(Math.Atan2(inTo.Y - inFrom.Y, inTo.X - inFrom.X)),
            outOf = Turn(Math.Atan2(outTo.Y - outFrom.Y, outTo.X - outFrom.X));
        double half = (outOf - into) / 2,
            angle = into + half;
        return Turn(Math.Abs(half) > Math.PI / 2 ? angle - Math.PI : angle);

        static double Turn(double angle) => angle < 0 ? angle + Math.Tau : angle;
    }

    /// <summary>A segment of a path with its curves as cubics.</summary>
    /// <param name="Kind">What the segment is; never a quadratic.</param>
    /// <param name="First">The first control point of a curve.</param>
    /// <param name="Second">The second control point of a curve.</param>
    /// <param name="At">Where it ends.</param>
    private readonly record struct Vertex(PathVerb Kind, PointD First, PointD Second, PointD At);
}
