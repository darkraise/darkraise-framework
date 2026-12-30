using System.Numerics;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// A fill with a pattern (SVG 2 §14.3) as copies of its tile, cut out with the shape, under a shape with no fill: the
// rasterizer knows no pattern.
internal sealed partial class InlineSvg
{
    private const string PatternIsFillOnly = "An SVG pattern is drawn only as the fill of a shape.";

    // Most tiles of one fill.
    private const int MostTiles = 10_000;

    // Most patterns that take from one another what they do not say themselves.
    private const int MostTemplates = 16;

    private static readonly CssProperty FillOpacity = CssProperties.Find("fill-opacity")!;

    // While shapes are written into a clip path for what their fill covers, by the rule for that.
    private bool _cutsFill;

    // While a shape is written whose fill has been drawn apart.
    private bool _isFilled;

    private int _patterns;

    private HtmlElement? PatternOf(HtmlElement element, ComputedStyle style) =>
        element.LocalName is "path" or "rect" or "circle" or "ellipse" or "polyline" or "polygon"
        && _clip is null
        && PaintOf(style, Fill).Value is CssUrl url
        && PatternAt(url.Address) is { } pattern
        && !_copied.Contains(pattern)
            ? pattern
            : null;

    private HtmlElement? PatternAt(string address) =>
        address.Trim() is ['#', .. var id] && _targets.Find(_root.OwnerDocument, id) is { LocalName: "pattern" } pattern
            ? pattern
            : null;

    private void WritePattern(
        HtmlElement pattern,
        HtmlElement shape,
        ComputedStyle style,
        Vector2 view,
        string[] handed,
        int depth
    )
    {
        if (!IsVisible(style) || style.Get(Display) is CssKeyword { Name: "none" } || _targets.IsHidden(pattern))
            return;
        if (Drawing.OwnBoxOf(shape) is not { } box)
        {
            if (_isCopy)
                Report("An SVG pattern on a shape that a use element shows is not drawn.");
            return;
        }
        List<HtmlElement> sources = SourcesOf(pattern);
        foreach (HtmlElement source in sources)
            StepAttributes(source);
        string? Given(string name)
        {
            foreach (HtmlElement source in sources)
                if (source.GetAttributeValue(name) is { } value)
                    return value;
            return null;
        }
        ComputedStyle own = _styles.GetComputedStyle(pattern);
        bool isOfBox = Given("patternUnits") != "userSpaceOnUse";
        float Length(string name, float whole, float boxed) =>
            isOfBox
                ? (SvgReader.Length(Given(name), 1, own.FontSize) ?? 0) * boxed
                : SvgReader.Length(Given(name), whole, own.FontSize) ?? 0;
        var size = new Vector2(Length("width", view.X, box.Width), Length("height", view.Y, box.Height));
        var first = new Vector2(Length("x", view.X, box.Width), Length("y", view.Y, box.Height));
        if (isOfBox)
            first += new Vector2(box.X, box.Y);
        HtmlElement? content = sources.Find(source => source.Children.Any());
        Matrix3x2 matrix = SvgReader.Transform(Given("patternTransform"));
        if (content is null || !(size.X > 0 && size.Y > 0) || !Matrix3x2.Invert(matrix, out Matrix3x2 back))
            return;

        (Vector2 from, Vector2 to) = TilesUnder(box, back, first, size);
        Vector2 count = to - from;
        // A shape without an area has nothing to fill.
        if (count.X < 1 || count.Y < 1)
            return;
        if (!(count.X * count.Y <= MostTiles))
        {
            Report("An SVG pattern has more than 10,000 tiles in a shape: it is not drawn.");
            return;
        }

        string id = $"darkraise-pattern-{_patterns++}";
        _builder.Append("<clipPath");
        Attribute("id", id);
        _builder.Append("><").Append(ElementName(shape.LocalName));
        (bool wasCopy, _isCopy, _cutsFill) = (_isCopy, true, true);
        WriteAttributes(shape, style, view, handed, grouped: true);
        (_isCopy, _cutsFill) = (wasCopy, false);
        _builder.Append("/></clipPath><g");
        Attribute("clip-path", $"url(#{id})");
        if (OpacityOf(style, FillOpacity) is < 1 and var opacity)
            Attribute("opacity", Number(opacity));
        _builder.Append("><g");
        Transform(matrix);
        _builder.Append('>');
        string? viewBox = Given("viewBox");
        string? aspect = Given("preserveAspectRatio");
        if (viewBox is null && Given("patternContentUnits") == "objectBoundingBox")
            (viewBox, aspect) = ($"0 0 {Number(size.X / box.Width)} {Number(size.Y / box.Height)}", "none");
        if (SvgReader.View(viewBox, aspect, size.X, size.Y) is var (_, inner))
            WriteTiles(pattern, content);
        _builder.Append("</g></g>");

        void WriteTiles(HtmlElement named, HtmlElement held)
        {
            (ComputedStyle? around, MarkedShape? marked) = (_around, _marked);
            bool nested = BeginCopy(named);
            (_around, _marked) = (null, null);
            // Counted in whole numbers: far from the origin, one more is the same float.
            (int columns, int tiles) = ((int)count.X, (int)count.X * (int)count.Y);
            for (int i = 0; i < tiles && _builder.Length <= Imaging.Svg.SvgDocument.MaxBytes && !IsPastCopies(); i++)
            {
                _styles.Meter?.Step(1);
                double x = first.X + ((double)from.X + i % columns) * size.X;
                double y = first.Y + ((double)from.Y + i / columns) * size.Y;
                WriteTile(held, new Vector2((float)x, (float)y));
            }
            (_around, _marked) = (around, marked);
            EndCopy(nested);
        }

        void WriteTile(HtmlElement held, Vector2 at)
        {
            _builder.Append("<svg");
            Attribute("x", Number(at.X));
            Attribute("y", Number(at.Y));
            Attribute("width", Number(size.X));
            Attribute("height", Number(size.Y));
            if (viewBox is not null)
                Attribute("viewBox", viewBox);
            if (aspect is not null)
                Attribute("preserveAspectRatio", aspect);
            _builder.Append('>');
            WriteChildren(held, inner, handed, depth + 1);
            _builder.Append("</svg>");
        }
    }

    // The pattern and those its href leads to, each of which gives what the ones before it lack.
    private List<HtmlElement> SourcesOf(HtmlElement pattern)
    {
        List<HtmlElement> sources = [pattern];
        while (
            sources.Count < MostTemplates
            && (sources[^1].GetAttributeValue("href") ?? sources[^1].GetAttributeValue("xlink:href")) is { } address
            && PatternAt(address) is { } next
            && !sources.Contains(next)
        )
            sources.Add(next);
        return sources;
    }

    // The columns and rows of tiles that reach into a box, the ends not among them.
    private static (Vector2 From, Vector2 To) TilesUnder(LayoutRect box, Matrix3x2 toTiles, Vector2 first, Vector2 size)
    {
        var low = new Vector2(float.PositiveInfinity);
        var high = new Vector2(float.NegativeInfinity);
        for (int corner = 0; corner < 4; corner++)
        {
            var at = new Vector2(box.X + (corner & 1) * box.Width, box.Y + (corner >> 1) * box.Height);
            Vector2 tile = (Vector2.Transform(at, toTiles) - first) / size;
            (low, high) = (Vector2.Min(low, tile), Vector2.Max(high, tile));
        }
        return (new Vector2(MathF.Floor(low.X), MathF.Floor(low.Y)), new Vector2(MathF.Ceiling(high.X), MathF.Ceiling(high.Y)));
    }
}
