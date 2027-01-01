// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/shapes.rs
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
    // The paths by the element's name and the value, which the copies of an element have in common.
    private readonly Dictionary<(string Name, string Value), GraphicsPath> _paths = [];

    private GraphicsPath? GetPath(SvgNode node, State state)
    {
        GraphicsPath? path = node.Name switch
        {
            "rect" => GetRectangle(node, state),
            "circle" => GetCircle(node, state),
            "ellipse" => GetEllipse(node, state),
            "line" => new PathBuilder()
                .MoveTo(GetLength(node, "x1", state), GetLength(node, "y1", state))
                .LineTo(GetLength(node, "x2", state), GetLength(node, "y2", state))
                .ToPath(),
            "polyline" or "polygon" when node.Get("points") is { } points => GetShared(node.Name, points),
            "path" when node.Get("d") is { } data => GetShared(node.Name, data),
            _ => null,
        };
        return path is { IsEmpty: false, Verbs.Length: >= 2 } ? path : null;
    }

    private GraphicsPath GetShared(string name, string value)
    {
        // A copy costs as much as the first, because what is done with the path takes as long.
        _work.ChargeReading(value);
        if (!_paths.TryGetValue((name, value), out GraphicsPath? path))
        {
            path = name == "path" ? SvgPathData.Parse(value, _work) : GetPoints(value, isClosed: name == "polygon");
            _paths.Add((name, value), path);
        }

        return path;
    }

    private static GraphicsPath? GetRectangle(SvgNode node, State state)
    {
        double width = GetLength(node, "width", state),
            height = GetLength(node, "height", state);
        if (!(width > 0 && height > 0))
            return null;
        double x = GetLength(node, "x", state),
            y = GetLength(node, "y", state);
        (double rx, double ry) = GetRadii(node, state);
        rx = Math.Min(rx, width / 2);
        ry = Math.Min(ry, height / 2);
        if (!(rx > 0))
            return GraphicsPath.Rectangle(new RectD(x, y, width, height));
        return new PathBuilder()
            .MoveTo(x + rx, y)
            .LineTo(x + width - rx, y)
            .ArcTo(rx, ry, 0, false, true, x + width, y + ry)
            .LineTo(x + width, y + height - ry)
            .ArcTo(rx, ry, 0, false, true, x + width - rx, y + height)
            .LineTo(x + rx, y + height)
            .ArcTo(rx, ry, 0, false, true, x, y + height - ry)
            .LineTo(x, y + ry)
            .ArcTo(rx, ry, 0, false, true, x + rx, y)
            .Close()
            .ToPath();
    }

    // One radius that is missing is as long as the other.
    private static (double X, double Y) GetRadii(SvgNode node, State state)
    {
        double? rx = node.GetLength("rx") is { Number: >= 0 } x ? ToUser(x, node, "rx", state) : null,
            ry = node.GetLength("ry") is { Number: >= 0 } y ? ToUser(y, node, "ry", state) : null;
        return (rx ?? ry ?? 0, ry ?? rx ?? 0);
    }

    private static GraphicsPath? GetCircle(SvgNode node, State state)
    {
        double radius = GetLength(node, "r", state);
        return GetEllipse(node, state, radius, radius);
    }

    private static GraphicsPath? GetEllipse(SvgNode node, State state)
    {
        (double rx, double ry) = GetRadii(node, state);
        return GetEllipse(node, state, rx, ry);
    }

    private static GraphicsPath? GetEllipse(SvgNode node, State state, double rx, double ry)
    {
        if (!(rx > 0 && ry > 0))
            return null;
        double x = GetLength(node, "cx", state),
            y = GetLength(node, "cy", state);
        return new PathBuilder()
            .MoveTo(x + rx, y)
            .ArcTo(rx, ry, 0, false, true, x, y + ry)
            .ArcTo(rx, ry, 0, false, true, x - rx, y)
            .ArcTo(rx, ry, 0, false, true, x, y - ry)
            .ArcTo(rx, ry, 0, false, true, x + rx, y)
            .Close()
            .ToPath();
    }

    private GraphicsPath GetPoints(string text, bool isClosed)
    {
        var reader = new SvgReader(text);
        var path = new PathBuilder();
        // What comes after the first mistake is left out, and so is a last x without a y.
        while (reader.TryReadListNumber(out double x) && reader.TryReadListNumber(out double y))
        {
            _work.AddNumbers(2);
            if (path.CurrentPoint is null)
                path.MoveTo(x, y);
            else
                path.LineTo(x, y);
        }

        if (isClosed && path.CurrentPoint is not null)
            path.Close();
        return path.ToPath();
    }

    private void AddShape(SvgNode node, GraphicsPath path, State state, SvgGroup parent)
    {
        RectD control = path.GetControlBounds();
        bool hasArea = control is { Width: > 0, Height: > 0 };
        SvgFill? fill = GetFill(node, hasArea, state);
        SvgStroke? stroke = GetStroke(node, hasArea, state);
        string visibility = node.FindValue("visibility") ?? "visible";
        bool isShown = visibility is not ("hidden" or "collapse");
        (fill, stroke) = Settle(fill, stroke, parent);

        SvgGroup? markers = null;
        if (isShown && HasMarkers(node))
        {
            Box bounds = SvgBoxes.Of(path);
            var context = new SvgPaintContext(true, parent.RootTransform, bounds.HasArea() ? bounds.ToRect() : null);
            State markerState = state with
            {
                ContextFill = fill is null ? null : fill with { Context = context },
                ContextStroke = stroke is null ? null : stroke with { Context = context },
            };
            markers = new SvgGroup { RootTransform = parent.RootTransform };
            AddMarkers(node, path, markerState, markers);
            markers.Measure();
        }

        SvgPaintOrder order = SvgPaintOrder.Parse(node.FindValue("paint-order"));
        var shape = SvgShape.Create(
            path,
            fill,
            stroke,
            parent.RootTransform,
            _work.Limits.Graphics,
            isShown && (fill is not null || stroke is not null),
            order.IsStrokeFirst,
            node.FindValue("shape-rendering") is "optimizeSpeed" or "crispEdges"
        );
        if (shape is null)
            return;
        switch (markers is null ? 2 : order.MarkerIndex)
        {
            case 0:
                parent.Children.Add(markers!);
                parent.Children.Add(shape);
                break;
            case 1:
                SvgShape filled = shape.With(fill, null),
                    stroked = shape.With(null, stroke);
                parent.Children.Add(order.IsStrokeFirst ? stroked : filled);
                parent.Children.Add(markers!);
                parent.Children.Add(order.IsStrokeFirst ? filled : stroked);
                break;
            default:
                parent.Children.Add(shape);
                if (markers is not null)
                    parent.Children.Add(markers);
                break;
        }
    }

    // Paints from the shape a marker belongs to are measured there.
    private static (SvgFill?, SvgStroke?) Settle(SvgFill? fill, SvgStroke? stroke, SvgGroup parent)
    {
        if (fill?.Context is { IsShape: true } fillContext)
            fill = fill with { Paint = Resolve(fill.Paint, fillContext, parent.RootTransform) ?? fill.Paint, Context = null };
        if (stroke?.Context is { IsShape: true } strokeContext)
        {
            stroke = stroke with
            {
                Paint = Resolve(stroke.Paint, strokeContext, parent.RootTransform) ?? stroke.Paint,
                Context = null,
            };
        }

        return (fill, stroke);
    }

    /// <summary>In which order a shape's fill, stroke and markers are drawn.</summary>
    /// <param name="IsStrokeFirst">Whether the stroke lies under the fill.</param>
    /// <param name="MarkerIndex">How many of the two lie under the markers.</param>
    private readonly record struct SvgPaintOrder(bool IsStrokeFirst, int MarkerIndex)
    {
        private static readonly SvgPaintOrder Normal = new(false, 2);

        internal static SvgPaintOrder Parse(string? text)
        {
            if (text is null)
                return Normal;
            string[] words = text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            string[] all = ["fill", "stroke", "markers"];
            if (words.Length > 3 || words.Distinct().Count() != words.Length || words.Except(all).Any())
                return Normal;
            string[] order = [.. words, .. all.Except(words)];
            return new SvgPaintOrder(
                Array.IndexOf(order, "stroke") < Array.IndexOf(order, "fill"),
                Array.IndexOf(order, "markers")
            );
        }
    }
}
