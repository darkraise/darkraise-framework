// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/paint_server.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

internal sealed partial class SvgConverter
{
    private readonly Shared<(SvgPaint Paint, double Opacity)?> _servers = new();

    private static readonly Stroke PlainPen = new();

    // Pens by the text of their dashes, where that comes to the same for every element.
    private readonly Dictionary<string, Stroke> _pens = [];

    private SvgFill? GetFill(SvgNode node, bool hasArea, State state)
    {
        if (state.IsInClip)
            return SvgFill.Black with { Rule = GetRule(node, "clip-rule") };
        (SvgPaint Paint, double Opacity, SvgPaintContext? Context)? paint = (SvgFill.Black.Paint, 1, null);
        if (node.Ancestors.FirstOrDefault(outer => outer.Has("fill")) is { } owner)
        {
            SvgPaintValue value =
                SvgPaintValue.Parse(owner.Get("fill")!) ?? new SvgPaintValue(SvgPaintKind.Color, SvgColors.Black);
            paint = GetPaint(owner, value, hasArea, state);
        }

        if (paint is not { } found)
            return null;
        double opacity = node.Find("fill-opacity")?.GetOpacity("fill-opacity") ?? 1;
        return new SvgFill(found.Paint, found.Opacity * opacity, GetRule(node, "fill-rule"), found.Context);
    }

    private static FillRule GetRule(SvgNode node, string attribute) =>
        node.FindValue(attribute) == "evenodd" ? FillRule.EvenOdd : FillRule.NonZero;

    private SvgStroke? GetStroke(SvgNode node, bool hasArea, State state)
    {
        if (state.IsInClip || node.Ancestors.FirstOrDefault(outer => outer.Has("stroke")) is not { } owner)
            return null;
        if (SvgPaintValue.Parse(owner.Get("stroke")!) is not { } value || GetPaint(owner, value, hasArea, state) is not { } paint)
            return null;
        double width = FindLength(node, "stroke-width", state, 1);
        if (!(width > 0) || !double.IsFinite(width))
            return null;
        double miter = node.Find("stroke-miterlimit")?.GetNumber("stroke-miterlimit") ?? 4,
            offset = FindLength(node, "stroke-dashoffset", state, 0);
        double opacity = node.Find("stroke-opacity")?.GetOpacity("stroke-opacity") ?? 1;
        Stroke pen = GetDashedPen(node, state) with
        {
            Width = width,
            Cap = node.FindValue("stroke-linecap") switch
            {
                "round" => LineCap.Round,
                "square" => LineCap.Square,
                _ => LineCap.Butt,
            },
            Join = node.FindValue("stroke-linejoin") switch
            {
                "miter-clip" => LineJoin.MiterClip,
                "round" => LineJoin.Round,
                "bevel" => LineJoin.Bevel,
                _ => LineJoin.Miter,
            },
            MiterLimit = Math.Max(miter, 1),
            DashOffset = double.IsFinite(offset) ? offset : 0,
        };
        return new SvgStroke(paint.Paint, paint.Opacity * opacity, pen, paint.Context);
    }

    // A pen with the dashes that the nearest element with some has.
    private Stroke GetDashedPen(SvgNode node, State state)
    {
        if (node.Ancestors.FirstOrDefault(outer => outer.Has("stroke-dasharray")) is not { } owner)
            return PlainPen;
        string text = owner.Get("stroke-dasharray")!;
        _work.ChargeReading(text);
        if (_pens.TryGetValue(text, out Stroke? known))
            return known;
        var reader = new SvgReader(text);
        var dashes = new List<double>();
        bool isAbsolute = true;
        while (reader.TryReadListLength(out SvgLength length))
        {
            _work.AddNumbers(1);
            isAbsolute &= length.Unit is not (SvgUnit.Em or SvgUnit.Ex or SvgUnit.Percent);
            dashes.Add(ToUser(length, owner, "stroke-dasharray", state));
        }

        double sum = dashes.Sum();
        Stroke pen = PlainPen;
        if (!dashes.Exists(dash => !(dash >= 0)) && sum > 0 && double.IsFinite(sum))
        {
            if (dashes.Count % 2 != 0)
            {
                _work.AddNumbers(dashes.Count);
                dashes.AddRange(dashes);
            }

            pen = new Stroke { Dashes = dashes };
        }

        if (isAbsolute)
            _pens.Add(text, pen);
        return pen;
    }

    private (SvgPaint Paint, double Opacity, SvgPaintContext? Context)? GetPaint(
        SvgNode owner,
        SvgPaintValue value,
        bool hasArea,
        State state
    )
    {
        switch (value.Kind)
        {
            case SvgPaintKind.ContextFill:
                state.Influence.AddContext();
                return state.ContextFill is { } fill ? (fill.Paint, 1, fill.Context) : null;
            case SvgPaintKind.ContextStroke:
                state.Influence.AddContext();
                return state.ContextStroke is { } stroke ? (stroke.Paint, 1, stroke.Context) : null;
            case SvgPaintKind.CurrentColor:
                return Solid(owner.Find("color")?.GetColor("color") ?? SvgColors.Black);
            case SvgPaintKind.Color:
                return Solid(value.Color);
            case SvgPaintKind.Url:
                if (_tree.TryFind(value.Id, out SvgNode? server))
                {
                    if (server.Name is not ("linearGradient" or "radialGradient" or "pattern") || _open.Contains(server))
                        return null;
                    // A box without an area has no units to measure the paint in.
                    if (GetServer(server, state) is { } found && (hasArea || !IsAreaRelative(found.Paint)))
                        return (found.Paint, found.Opacity, null);
                }

                return value.Fallback is null ? null : GetPaint(owner, value.Fallback, hasArea, state);
            default:
                return null;
        }

        static (SvgPaint, double, SvgPaintContext?) Solid(ColorRgba color) =>
            (new SvgSolid(color with { A = 255 }), color.A / 255d, null);
    }

    private static bool IsAreaRelative(SvgPaint paint) =>
        paint switch
        {
            SvgPattern pattern => pattern.IsBoxRelative,
            _ => paint.NeedsBox,
        };

    // A gradient or a pattern, or the one colour that a gradient with too few stops comes to.
    private (SvgPaint Paint, double Opacity)? GetServer(SvgNode node, State state)
    {
        if (_servers.TryGet(node, state, out (SvgPaint, double)? known))
            return known;
        state = state.ForShared();
        Enter();
        _open.Add(node);
        (SvgPaint, double)? server = node.Name == "pattern" ? GetPattern(node, state) : GetGradient(node, state);
        _open.Remove(node);
        _depth--;
        _servers.Add(node, state, server);
        return server;
    }

    private (SvgPaint, double)? GetGradient(SvgNode node, State state)
    {
        SvgNode? holder = null;
        foreach (SvgNode link in Links(node))
        {
            if (link.Name is not ("linearGradient" or "radialGradient"))
                return null;
            _work.Charge(link.Children.Count);
            if (link.Elements.Any(child => child.Name == "stop"))
            {
                holder = link;
                break;
            }
        }

        if (holder is null)
            return null;
        List<Stop> stops = GetStops(holder);
        if (stops.Count < 2)
            return (new SvgSolid(stops[0].Color), stops[0].Opacity);
        bool isRelative = IsBoxRelative(Owner(node, "gradientUnits").Get("gradientUnits"), true);
        Matrix3x2D transform = GetTransform(Owner(node, "gradientTransform"), "gradientTransform", state);
        GradientSpread spread = Owner(node, "spreadMethod").Get("spreadMethod") switch
        {
            "reflect" => GradientSpread.Reflect,
            "repeat" => GradientSpread.Repeat,
            _ => GradientSpread.Pad,
        };
        ImmutableArray<GradientStop> colors =
        [
            .. stops.Select(stop => new GradientStop(
                stop.Offset,
                new Vector4(stop.Color.R / 255f, stop.Color.G / 255f, stop.Color.B / 255f, (float)stop.Opacity)
            )),
        ];
        if (node.Name == "linearGradient")
        {
            var start = new PointD(Number("x1", default), Number("y1", default));
            var end = new PointD(Number("x2", Whole), Number("y2", default));
            return (new SvgGradient(start, end, null, isRelative, transform, spread, colors), 1);
        }

        SvgLength half = SvgLength.Percent(50);
        double radius = Number("r", half);
        if (!(radius > 0))
            return (new SvgSolid(stops[^1].Color), stops[^1].Opacity);
        double x = Number("cx", half),
            y = Number("cy", half);
        var focus = new PointD(Number("fx", SvgLength.Of(x)), Number("fy", SvgLength.Of(y)));
        return (new SvgGradient(focus, new PointD(x, y), radius, isRelative, transform, spread, colors), 1);

        double Number(string attribute, SvgLength otherwise) =>
            GetLength(Owner(node, attribute), attribute, isRelative, state, otherwise);
    }

    private List<Stop> GetStops(SvgNode gradient)
    {
        var stops = new List<Stop>();
        double before = 0;
        _work.Charge(gradient.Children.Count);
        foreach (SvgNode node in gradient.Elements)
        {
            if (node.Name != "stop")
                continue;
            _work.AddElement();
            _work.Charge(node.Length);
            double offset = node.GetLength("offset") switch
            {
                { Unit: SvgUnit.None } number => number.Number,
                { Unit: SvgUnit.Percent } share => share.Number / 100,
                _ => before,
            };
            before = offset;
            ColorRgba color =
                (node.Get("stop-color") == "currentColor" ? node.Find("color")?.GetColor("color") : node.GetColor("stop-color"))
                ?? SvgColors.Black;
            double opacity = color.A / 255d * (node.GetOpacity("stop-opacity") ?? 1);
            stops.Add(new Stop(Math.Clamp(offset, 0, 1), color with { A = 255 }, opacity));
        }

        // Of the stops in one place only the first and the last count, and a stop is never before the one ahead of it.
        for (int i = 1; i < stops.Count; i++)
        {
            if (stops[i].Offset < stops[i - 1].Offset)
                stops[i] = stops[i] with { Offset = stops[i - 1].Offset };
        }

        return stops;
    }

    private (SvgPaint, double)? GetPattern(SvgNode node, State state)
    {
        SvgNode? holder = null;
        foreach (SvgNode link in Links(node))
        {
            if (link.Name != "pattern")
                return null;
            if (link.Children.Count > 0)
            {
                holder = link;
                break;
            }
        }

        if (holder is null)
            return null;
        SvgViewBox? view = Owner(node, "viewBox").ViewBox is { } box
            ? box with
            {
                Aspect = Owner(node, "preserveAspectRatio").Aspect,
            }
            : null;
        bool isRelative = IsBoxRelative(Owner(node, "patternUnits").Get("patternUnits"), true),
            isContentRelative = IsBoxRelative(Owner(node, "patternContentUnits").Get("patternContentUnits"), false);
        Matrix3x2D transform = GetTransform(Owner(node, "patternTransform"), "patternTransform", state);
        var area = new RectD(Number("x"), Number("y"), Number("width"), Number("height"));
        if (!area.HasArea())
            return null;
        var root = new SvgGroup();
        if (view is { } fitted && !isRelative && !isContentRelative)
        {
            Matrix3x2D fit = fitted.FitInto(area.Width, area.Height);
            root = new SvgGroup { Transform = fit, RootTransform = fit };
            view = null;
        }

        AddChildren(holder, state, root);
        if (root.Children.Count == 0)
            return null;
        root.Measure();
        ResolvePaints(root, Matrix3x2D.Identity, null, null);
        return (new SvgPattern(root, area, isRelative, isContentRelative, transform, view), 1);

        double Number(string attribute) => GetLength(Owner(node, attribute), attribute, isRelative, state, default);
    }

    private IEnumerable<SvgNode> Links(SvgNode node)
    {
        foreach (SvgNode link in _tree.Links(node))
        {
            _work.Charge(8 + link.Length);
            yield return link;
        }
    }

    // The element that an attribute of a paint server is taken from: the server or one it names.
    private SvgNode Owner(SvgNode node, string attribute)
    {
        if (node.Has(attribute))
            return node;
        foreach (SvgNode link in Links(node))
        {
            bool isSameKind = attribute switch
            {
                "x1" or "y1" or "x2" or "y2" => link.Name == "linearGradient",
                "cx" or "cy" or "r" or "fx" or "fy" => link.Name == "radialGradient",
                "gradientUnits" or "spreadMethod" or "gradientTransform" => link.Name is "linearGradient" or "radialGradient",
                _ => link.Name == node.Name,
            };
            if (!isSameKind)
                break;
            if (link.Has(attribute))
                return link;
        }

        return node;
    }

    // Measures the paints that depend on the box of the shape or the use they are for, which are known by now.
    private void ResolvePaints(SvgGroup group, Matrix3x2D contextTransform, Box? contextBounds, Box? textBounds)
    {
        SvgWork.CheckStack();
        if (group.IsContext)
            (contextTransform, contextBounds) = (group.RootTransform, group.Bounds);
        textBounds = group.TextBounds ?? textBounds;
        foreach (SvgItem child in group.Children)
        {
            _work.Charge(8);
            switch (child)
            {
                case SvgGroup inner:
                    for (SvgMask? mask = inner.Mask; mask is { IsPainted: false }; mask = mask.Mask)
                    {
                        mask.IsPainted = true;
                        ResolvePaints(mask.Root, contextTransform, contextBounds, null);
                    }

                    foreach (SvgFilterPicture picture in inner.Filters.SelectMany(filter => filter.Pictures))
                    {
                        if (picture.IsPainted)
                            continue;
                        picture.IsPainted = true;
                        ResolvePaints(picture.Root, contextTransform, contextBounds, null);
                    }

                    ResolvePaints(inner, contextTransform, contextBounds, textBounds);
                    break;
                case SvgShape shape:
                    Box box = textBounds ?? shape.Bounds;
                    if (shape.Fill is { } fill)
                    {
                        SvgPaint? paint = Resolve(fill.Paint, Context(fill.Context, box), shape.RootTransform);
                        shape.Fill = paint is null ? null : fill with { Paint = paint, Context = null };
                    }

                    if (shape.Stroke is { } stroke)
                    {
                        SvgPaint? paint = Resolve(stroke.Paint, Context(stroke.Context, box), shape.RootTransform);
                        shape.Stroke = paint is null ? null : stroke with { Paint = paint, Context = null };
                    }

                    break;
            }
        }

        SvgPaintContext Context(SvgPaintContext? own, Box box)
        {
            Box? measure = own is null ? box : contextBounds;
            RectD? area = measure is { } known && known.HasArea() ? known.ToRect() : null;
            return new SvgPaintContext(own is not null, contextTransform, area);
        }
    }

    // The paint in the coordinates of the shape it is for; null when it needs a box and there is none.
    private static SvgPaint? Resolve(SvgPaint paint, SvgPaintContext context, in Matrix3x2D shapeTransform)
    {
        if (paint.NeedsBox)
        {
            if (context.Bounds is not { } bounds)
                return null;
            paint = Measure(paint, bounds);
        }

        if (!context.IsShape || paint is SvgSolid)
            return paint;
        // From the context's coordinates to the shape's own.
        if (!Matrices.TryInvert(shapeTransform, out Matrix3x2D toShape))
            return paint;
        Matrix3x2D place = toShape * context.RootTransform;
        return paint switch
        {
            SvgGradient gradient => gradient with { Transform = place * gradient.Transform },
            SvgPattern pattern => pattern with { Transform = place * pattern.Transform },
            _ => paint,
        };
    }

    private static SvgPaint Measure(SvgPaint paint, RectD bounds)
    {
        switch (paint)
        {
            case SvgGradient gradient:
                return gradient with { Transform = SvgBoxes.UnitTo(bounds) * gradient.Transform, IsBoxRelative = false };
            case SvgPattern pattern:
                RectD area = pattern.IsBoxRelative ? WithinUnit(pattern.Area, bounds) : pattern.Area;
                Matrix3x2D? fit =
                    pattern.ViewBox is { } view ? view.FitInto(area.Width, area.Height)
                    : pattern.IsContentBoxRelative ? Matrix3x2D.Scale(bounds.Width, bounds.Height)
                    : null;
                SvgGroup root = pattern.Root;
                if (fit is { } transform)
                    root = root.With(transform);

                return new SvgPattern(root, area, false, false, pattern.Transform, null);
            default:
                return paint;
        }
    }

    // A rectangle given in shares of a box.
    private static RectD WithinUnit(RectD share, RectD box) =>
        new(box.X + (share.X * box.Width), box.Y + (share.Y * box.Height), share.Width * box.Width, share.Height * box.Height);

    private readonly record struct Stop(double Offset, ColorRgba Color, double Opacity);
}
