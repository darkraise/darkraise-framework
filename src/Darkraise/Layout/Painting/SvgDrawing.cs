using System.Numerics;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout.Painting;

/// <summary>
/// The shapes of an inline svg as laid out in its content box: which one the pointer hits, by its fill and its stroke, and
/// the box of each. The <c>transform</c> attribute places them, as in the picture the host draws. Text, <c>use</c> and what
/// is only drawn by reference have no shape, and a svg whose outlines take more points than its page may hold has none at
/// all: it is hit as a whole.
/// </summary>
internal sealed class SvgDrawing
{
    // What the outlines of a page's drawings may take together: 8 MB, and some milliseconds for a hit test of them all.
    internal const int MaxPoints = 1_000_000;

    // What a shape costs besides its outline, in points, and how many characters of an attribute or a transform cost one.
    private const int ShapeCost = 24;
    private const int TextPerPoint = 16;
    private const int TransformPerPoint = 4;

    private static readonly CssProperty Fill = CssProperties.Find("fill")!;
    private static readonly CssProperty Stroke = CssProperties.Find("stroke")!;
    private static readonly CssProperty StrokeWidth = CssProperties.Find("stroke-width")!;
    private static readonly CssProperty Display = CssProperties.Find("display")!;

    private readonly StyleEngine _styles;
    private readonly SvgOutline _outline;
    private readonly List<Shape> _shapes = [];
    private readonly Dictionary<HtmlElement, Shape> _byElement = new(ReferenceEqualityComparer.Instance);
    private readonly int _maxPoints;
    private int _cost;

    /// <summary>Reads the shapes of <paramref name="root"/>, its content box a width by a height, within a number of points.</summary>
    internal SvgDrawing(HtmlElement root, StyleEngine styles, float width, float height, int maxPoints)
    {
        _styles = styles;
        _outline = new SvgOutline(maxPoints);
        _maxPoints = maxPoints;
        Read(root, width, height);
        if (_outline.IsFull || Cost > maxPoints)
        {
            _shapes.Clear();
            _byElement.Clear();
        }
        // A group's box is what its shapes take in its own units. Every shape stands after the group it is in.
        for (int i = _shapes.Count - 1; i > 0; i--)
            if (_shapes[i] is { Box: { } box, Parent: { } parent } shape)
                parent.Box = Union(parent.Box, BoxUnder(box, shape.ToParent));
    }

    /// <summary>The points it took of those the page may hold.</summary>
    internal int Cost => _cost + _outline.PointCount;

    /// <summary>
    /// The topmost shape at a point, from the content box's top left, that the pointer does not pass through; null when there is
    /// none.
    /// </summary>
    internal HtmlElement? HitTest(float x, float y, Func<HtmlElement, bool>? passes)
    {
        _styles.Meter?.Step(1 + _shapes.Count);
        for (int i = _shapes.Count - 1; i >= 0; i--)
        {
            Shape shape = _shapes[i];
            if (
                (shape.TakesFill || shape.TakesStroke)
                && IsHit(shape, new Vector2(x, y))
                && passes?.Invoke(shape.Element) != true
            )
                return shape.Element;
        }
        return null;
    }

    /// <summary>The box of an element's shapes, their strokes left out, from the content box's top left; null without one.</summary>
    internal LayoutRect? BoxOf(HtmlElement element) =>
        _byElement.TryGetValue(element, out Shape? shape) && shape.Box is { } box ? BoxUnder(box, shape.ToRoot) : null;

    /// <summary>The box of an element's shapes in its own units, as <c>getBBox()</c> gives it; null without one.</summary>
    internal LayoutRect? OwnBoxOf(HtmlElement element) => _byElement.GetValueOrDefault(element)?.Box;

    private bool IsHit(Shape shape, Vector2 at)
    {
        if (shape.FromRoot is not { } inverse || shape.Box is not { } box)
            return false;
        Vector2 p = Vector2.Transform(at, inverse);
        // A mitred corner reaches as far as four half widths.
        float reach = shape.TakesStroke ? shape.Pen.Half * 4 : 0;
        if (p.X < box.X - reach || p.X > box.Right + reach || p.Y < box.Y - reach || p.Y > box.Bottom + reach)
            return false;
        for (Clip? clip = shape.Clip; clip is not null; clip = clip.Outer)
            if (!clip.Contains(at))
                return false;
        return shape.TakesFill && (shape.IsBox || _outline.Fills(shape.From, shape.To, shape.IsEvenOdd, p))
            || shape.TakesStroke && _outline.Strokes(shape.From, shape.To, shape.Pen, p);
    }

    // What an element hands down to its children: the group they are in, the size percentages are of, and the attributes
    // that inherit and that no style sheet of the page sets.
    private readonly record struct Scope(
        Shape Group,
        Clip? Clip,
        Vector2 View,
        string? Cap = null,
        string? Join = null,
        string? FillRule = null
    );

    private void Read(HtmlElement root, float width, float height)
    {
        if (SvgReader.View(Text(root, "viewBox"), Text(root, "preserveAspectRatio"), width, height) is not var (matrix, view))
            return;
        var whole = new Shape(root, null, matrix, matrix);
        Add(whole);
        // The next node of each element that is open, the innermost last.
        var open = new Stack<(HtmlNode? Next, Scope Scope)>();
        open.Push((root.FirstChild, Inherit(root, new Scope(whole, null, view))));
        while (open.TryPop(out (HtmlNode? Next, Scope Scope) at) && !_outline.IsFull && Cost <= _maxPoints)
        {
            if (at.Next is not { } node)
                continue;
            open.Push((node.NextSibling, at.Scope));
            if (node is not HtmlElement element)
                continue;
            Charge(1);
            if (ReadElement(element, Inherit(element, at.Scope)) is { } inner && open.Count < LayoutLimits.MaxTreeDepth)
                open.Push((element.FirstChild, inner));
        }
    }

    private Scope Inherit(HtmlElement element, Scope scope) =>
        scope with
        {
            Cap = Text(element, "stroke-linecap") ?? scope.Cap,
            Join = Text(element, "stroke-linejoin") ?? scope.Join,
            FillRule = Text(element, "fill-rule") ?? scope.FillRule,
        };

    // An attribute about to be read, which costs its length; null past what the drawing may cost.
    private string? Text(HtmlElement element, string name, int perPoint = TextPerPoint)
    {
        string? text = element.GetAttributeValue(name);
        Charge((text?.Length ?? 0) / perPoint);
        return Cost > _maxPoints ? null : text?.Trim();
    }

    private void Charge(int points)
    {
        _cost += points;
        _styles.Meter?.Step(points);
    }

    // Adds an element's shape; what its children are in when it is drawn as a group of them.
    private Scope? ReadElement(HtmlElement element, Scope scope)
    {
        string name = element.LocalName;
        if (
            name
                is not (
                    "g"
                    or "a"
                    or "switch"
                    or "svg"
                    or "path"
                    or "rect"
                    or "circle"
                    or "ellipse"
                    or "line"
                    or "polyline"
                    or "polygon"
                    or "image"
                )
            || _styles.StyleOf(element) is not { } style
            || style.Keyword(Display) == "none"
        )
            return null;
        Matrix3x2 own = SvgReader.Transform(Text(element, "transform", TransformPerPoint));
        if (name == "svg")
            return Nested(element, style, own, scope);
        var shape = new Shape(element, scope.Group, own, own * scope.Group.ToRoot) { Clip = scope.Clip };
        Add(shape);
        if (name is "g" or "a" or "switch")
            return scope with { Group = shape };
        shape.From = _outline.Mark;
        _outline.Scale = MathF.Sqrt(Math.Abs(shape.ToRoot.GetDeterminant()));
        Draw(element, style, scope.View);
        shape.To = _outline.Mark;
        shape.Box = BoxOf(_outline.Points(shape.From, shape.To));
        shape.IsBox = name == "image";
        shape.IsEvenOdd = scope.FillRule == "evenodd";
        SetPointer(shape, style, scope);
        return null;
    }

    // A nested svg shows its content through a view of its own.
    private Scope? Nested(HtmlElement element, ComputedStyle style, Matrix3x2 own, Scope scope)
    {
        float x = Length(element, "x", scope.View.X, style) ?? 0;
        float y = Length(element, "y", scope.View.Y, style) ?? 0;
        float width = Length(element, "width", scope.View.X, style) ?? scope.View.X;
        float height = Length(element, "height", scope.View.Y, style) ?? scope.View.Y;
        if (
            width <= 0
            || height <= 0
            || SvgReader.View(Text(element, "viewBox"), Text(element, "preserveAspectRatio"), width, height)
                is not var (matrix, view)
        )
            return null;
        Matrix3x2 toParent = matrix * Matrix3x2.CreateTranslation(x, y) * own;
        var shape = new Shape(element, scope.Group, toParent, toParent * scope.Group.ToRoot);
        Add(shape);
        var port = new LayoutRect(x, y, width, height);
        return scope with { Group = shape, View = view, Clip = new Clip(port, Inverse(own * scope.Group.ToRoot), scope.Clip) };
    }

    private void Add(Shape shape)
    {
        Charge(ShapeCost);
        _shapes.Add(shape);
        _byElement[shape.Element] = shape;
    }

    private void Draw(HtmlElement element, ComputedStyle style, Vector2 view)
    {
        float X(string name) => Length(element, name, view.X, style) ?? 0;
        float Y(string name) => Length(element, name, view.Y, style) ?? 0;
        switch (element.LocalName)
        {
            case "path":
                _outline.Path(Text(element, "d"));
                break;
            case "polyline" or "polygon":
                _outline.Poly(Text(element, "points"), closed: element.LocalName == "polygon");
                break;
            case "line":
                _outline.MoveTo(new Vector2(X("x1"), Y("y1")));
                _outline.LineTo(new Vector2(X("x2"), Y("y2")));
                break;
            case "circle":
                float r = Length(element, "r", view.Length() / MathF.Sqrt(2), style) ?? 0;
                if (r > 0)
                    _outline.Ellipse(new Vector2(X("cx"), Y("cy")), new Vector2(r));
                break;
            case "ellipse":
                (float? across, float? down) = Radii(element, style, view);
                if (across > 0 && down > 0)
                    _outline.Ellipse(new Vector2(X("cx"), Y("cy")), new Vector2(across.Value, down.Value));
                break;
            case "rect" or "image":
                var size = new Vector2(X("width"), Y("height"));
                if (size.X <= 0 || size.Y <= 0)
                    break;
                var from = new Vector2(X("x"), Y("y"));
                (float? rx, float? ry) = element.LocalName == "rect" ? Radii(element, style, view) : default;
                _outline.RoundedRect(from, from + size, Vector2.Min(new Vector2(rx ?? 0, ry ?? 0), size / 2));
                break;
        }
    }

    // One radius that is not given is the other one.
    private (float? X, float? Y) Radii(HtmlElement element, ComputedStyle style, Vector2 view)
    {
        float? x = Length(element, "rx", view.X, style);
        float? y = Length(element, "ry", view.Y, style);
        return (x ?? y, y ?? x);
    }

    private float? Length(HtmlElement element, string name, float basis, ComputedStyle style) =>
        SvgReader.Length(Text(element, name), basis, style.FontSize);

    // SVG 2 §15.6: what of a shape takes the pointer.
    private static void SetPointer(Shape shape, ComputedStyle style, Scope scope)
    {
        bool visible = style.IsVisible();
        bool filled = shape.IsBox || style.Get(Fill) is not CssKeyword { Name: "none" };
        bool stroked = !shape.IsBox && style.Get(Stroke) is not CssKeyword { Name: "none" };
        (shape.TakesFill, shape.TakesStroke) = style.Keyword(PaintStyles.PointerEvents) switch
        {
            "none" => (false, false),
            "visiblefill" => (visible, false),
            "visiblestroke" => (false, visible),
            "visible" => (visible, visible),
            "painted" => (filled, stroked),
            "fill" => (true, false),
            "stroke" => (false, true),
            "all" => (true, true),
            "bounding-box" => (true, false),
            _ => (visible && filled, visible && stroked),
        };
        shape.IsBox |= style.Keyword(PaintStyles.PointerEvents) == "bounding-box";
        float width = style.Get(StrokeWidth) is CssNumeric numeric
            ? (float)numeric.Resolve(style.Lengths, scope.View.Length() / MathF.Sqrt(2))
            : 1;
        if (shape.IsBox || !(width > 0 && float.IsFinite(width)))
            shape.TakesStroke = false;
        SvgCap cap = scope.Cap switch
        {
            "round" => SvgCap.Round,
            "square" => SvgCap.Square,
            _ => SvgCap.Butt,
        };
        shape.Pen = new SvgPen(width / 2, cap, HasMiter: scope.Join is null or "miter");
    }

    private static Matrix3x2? Inverse(Matrix3x2 matrix) => Matrix3x2.Invert(matrix, out Matrix3x2 inverse) ? inverse : null;

    private static LayoutRect? BoxOf(ReadOnlySpan<Vector2> points)
    {
        if (points.IsEmpty)
            return null;
        Vector2 least = points[0];
        Vector2 most = points[0];
        foreach (Vector2 point in points)
        {
            least = Vector2.Min(least, point);
            most = Vector2.Max(most, point);
        }
        return new LayoutRect(least.X, least.Y, most.X - least.X, most.Y - least.Y);
    }

    private static LayoutRect BoxUnder(LayoutRect box, Matrix3x2 matrix)
    {
        ReadOnlySpan<Vector2> corners =
        [
            Vector2.Transform(new Vector2(box.X, box.Y), matrix),
            Vector2.Transform(new Vector2(box.Right, box.Y), matrix),
            Vector2.Transform(new Vector2(box.X, box.Bottom), matrix),
            Vector2.Transform(new Vector2(box.Right, box.Bottom), matrix),
        ];
        return BoxOf(corners)!.Value;
    }

    private static LayoutRect Union(LayoutRect? box, LayoutRect other) => box is { } some ? some.Union(other) : other;

    // The view of a nested svg, which hides what lies outside it.
    private sealed record Clip(LayoutRect Port, Matrix3x2? FromRoot, Clip? Outer)
    {
        internal bool Contains(Vector2 at)
        {
            if (FromRoot is not { } inverse)
                return false;
            Vector2 p = Vector2.Transform(at, inverse);
            return p.X >= Port.X && p.X < Port.Right && p.Y >= Port.Y && p.Y < Port.Bottom;
        }
    }

    private sealed class Shape(HtmlElement element, Shape? parent, Matrix3x2 toParent, Matrix3x2 toRoot)
    {
        internal HtmlElement Element { get; } = element;

        internal Shape? Parent { get; } = parent;

        internal Matrix3x2 ToParent { get; } = toParent;

        internal Matrix3x2 ToRoot { get; } = toRoot;

        internal Matrix3x2? FromRoot { get; } = Inverse(toRoot);

        internal Clip? Clip { get; init; }

        internal LayoutRect? Box { get; set; }

        internal (int Line, int Point) From { get; set; }

        internal (int Line, int Point) To { get; set; }

        // The whole box is hit, not what the outline encloses.
        internal bool IsBox { get; set; }

        internal bool IsEvenOdd { get; set; }

        internal bool TakesFill { get; set; }

        internal bool TakesStroke { get; set; }

        internal SvgPen Pen { get; set; }
    }
}
