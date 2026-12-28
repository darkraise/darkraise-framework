using System.Numerics;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// Markers (SVG 2 §13.7) as copies of what the marker elements hold, at the vertices of the lines that name them: the
// rasterizer knows none. A shape with markers stands in a group with them, which has its place, clip and opacity.
internal sealed partial class InlineSvg
{
    // Most vertices of one shape that get a marker.
    private const int MostVertices = 100_000;

    private sealed record MarkedShape(ComputedStyle Style, MarkedShape? Outer);

    // The shape whose marker is being written.
    private MarkedShape? _marked;

    private bool HasMarkers(HtmlElement element, ComputedStyle style) =>
        element.LocalName is "path" or "line" or "polyline" or "polygon"
        && _clip is null
        && Markers.Any(property => MarkerOf(style, property) is not null)
        && IsVisible(style)
        && style.Get(Display) is not CssKeyword { Name: "none" };

    private HtmlElement? MarkerOf(ComputedStyle style, CssProperty property) =>
        style.Get(property) is CssUrl url
        && url.Address.Trim() is ['#', .. var id]
        && _targets.Find(_root.OwnerDocument, id) is { LocalName: "marker" } marker
        && !_copied.Contains(marker)
            ? marker
            : null;

    // The group of a shape that is drawn as more than itself.
    private void OpenGroup(HtmlElement element, ComputedStyle style, Vector2 view)
    {
        _builder.Append("<g");
        Transform(MatrixOf(element, style, view));
        if (OpacityOf(style, Opacity) is < 1 and var opacity)
            Attribute(Opacity.Name, Number(opacity));
        if (style.Get(ClipPath) is CssUrl)
            Attribute(ClipPath.Name, PaintText(style, ClipPath));
        _builder.Append('>');
    }

    private void WriteMarkers(HtmlElement element, ComputedStyle style, Vector2 view, string[] handed, int depth)
    {
        List<SvgOutline.Vertex> vertices = VerticesOf(element, style, view);
        _styles.Meter?.Step(1 + vertices.Count);
        if (vertices.Count > MostVertices)
        {
            Report("An SVG shape has too many points for markers: they are not shown.");
            return;
        }
        HtmlElement?[] markers = [.. Markers.Select(property => MarkerOf(style, property))];
        float line = style.Get(StrokeWidth) is CssNumeric width ? UserUnits(width, style, view) : 1;
        for (int i = 0; i < vertices.Count; i++)
        {
            // A path that only moves somewhere has its last marker alone.
            int at =
                i == vertices.Count - 1 ? 2
                : i == 0 ? 0
                : 1;
            if (markers[at] is { } marker && !WriteMarker(marker, style, vertices[i], at == 0, line, handed, depth))
                return;
        }
    }

    // Whether there is room for more.
    private bool WriteMarker(
        HtmlElement marker,
        ComputedStyle shape,
        SvgOutline.Vertex vertex,
        bool isFirst,
        float line,
        string[] handed,
        int depth
    )
    {
        ComputedStyle style = _styles.GetComputedStyle(marker);
        float Length(string name, float whole, float unset) =>
            SvgReader.Length(marker.GetAttributeValue(name), whole, style.FontSize) ?? unset;
        float width = Length("markerWidth", _width, 3);
        float height = Length("markerHeight", _height, 3);
        float scale = marker.GetAttributeValue("markerUnits") == "userSpaceOnUse" ? 1 : line;
        string? viewBox = marker.GetAttributeValue("viewBox");
        string? aspect = marker.GetAttributeValue("preserveAspectRatio");
        if (!(width > 0 && height > 0 && scale > 0) || SvgReader.View(viewBox, aspect, width, height) is not var (toBox, size))
            return true;
        string orient = marker.GetAttributeValue("orient")?.Trim() ?? "";
        Span<float> given = stackalloc float[1];
        float angle = orient switch
        {
            "auto" => vertex.Angle(),
            "auto-start-reverse" => vertex.Angle() + (isFirst ? 180 : 0),
            _ => new SvgReader(orient).TryNumbers(given) ? given[0] : 0,
        };
        var reference = Vector2.Transform(new Vector2(Length("refX", size.X, 0), Length("refY", size.Y, 0)), toBox);

        (ComputedStyle? around, MarkedShape? outer) = (_around, _marked);
        bool wasCopy = BeginCopy(marker);
        bool hasRoom = !IsPastCopies();
        if (hasRoom)
        {
            _around = null;
            _marked = new MarkedShape(shape, outer);
            _builder.Append("<g");
            Transform(
                Matrix3x2.CreateTranslation(-reference)
                    * Matrix3x2.CreateScale(scale)
                    * Matrix3x2.CreateRotation(SvgReader.Radians(angle))
                    * Matrix3x2.CreateTranslation(vertex.At)
            );
            if (OpacityOf(style, Opacity) is < 1 and var opacity)
                Attribute(Opacity.Name, Number(opacity));
            // An svg element cuts off what is outside its box, as a marker does.
            _builder.Append("><svg");
            Attribute("width", Number(width));
            Attribute("height", Number(height));
            if (viewBox is not null)
                Attribute("viewBox", viewBox);
            if (aspect is not null)
                Attribute("preserveAspectRatio", aspect);
            if (
                marker.GetAttributeValue("overflow")?.Trim() is "visible" or "auto"
                || style.Get(OverflowX) is CssKeyword { Name: "visible" }
            )
                Attribute("overflow", "visible");
            _builder.Append('>');
            WriteChildren(marker, size, handed, depth + 1);
            _builder.Append("</svg></g>");
            (_around, _marked) = (around, outer);
        }
        EndCopy(wasCopy);
        return hasRoom;
    }

    private static List<SvgOutline.Vertex> VerticesOf(HtmlElement element, ComputedStyle style, Vector2 view)
    {
        // Curves are of no matter here, only where they start and end.
        var outline = new SvgOutline(SvgDrawing.MaxPoints) { Scale = 0, Vertices = [] };
        float At(string name, float whole) => SvgReader.Length(element.GetAttributeValue(name), whole, style.FontSize) ?? 0;
        switch (element.LocalName)
        {
            case "path":
                outline.Path(element.GetAttributeValue("d"));
                break;
            case "line":
                outline.MoveTo(new Vector2(At("x1", view.X), At("y1", view.Y)));
                outline.LineTo(new Vector2(At("x2", view.X), At("y2", view.Y)));
                break;
            default:
                outline.Poly(element.GetAttributeValue("points"), closed: element.LocalName == "polygon");
                break;
        }
        return outline.Vertices;
    }
}
