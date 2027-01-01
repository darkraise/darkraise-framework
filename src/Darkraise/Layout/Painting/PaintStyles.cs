using System.Numerics;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout.Painting;

/// <summary>The properties painting reads, and their used values.</summary>
internal static class PaintStyles
{
    internal static readonly CssProperty ZIndex = P("z-index");
    internal static readonly CssProperty Opacity = P("opacity");
    internal static readonly CssProperty Visibility = P("visibility");
    internal static readonly CssProperty PointerEvents = P("pointer-events");
    internal static readonly CssProperty Transform = P("transform");
    internal static readonly CssProperty TransformOrigin = P("transform-origin");
    internal static readonly CssProperty Translate = P("translate");
    internal static readonly CssProperty Rotate = P("rotate");
    internal static readonly CssProperty Scale = P("scale");
    internal static readonly CssProperty ClipPath = P("clip-path");
    private static readonly CssProperty Clip = P("clip");
    private static readonly CssProperty BoxDecorationBreak = P("box-decoration-break");
    internal static readonly CssProperty BoxShadow = P("box-shadow");
    internal static readonly CssProperty TextShadow = P("text-shadow");
    internal static readonly CssProperty BackgroundColor = P("background-color");
    internal static readonly CssProperty BackgroundImage = P("background-image");
    internal static readonly CssProperty BackgroundPositionX = P("background-position-x");
    internal static readonly CssProperty BackgroundPositionY = P("background-position-y");
    internal static readonly CssProperty BackgroundSize = P("background-size");
    internal static readonly CssProperty BackgroundRepeat = P("background-repeat");
    internal static readonly CssProperty BackgroundOrigin = P("background-origin");
    internal static readonly CssProperty BackgroundAttachment = P("background-attachment");
    internal static readonly CssProperty BackgroundClip = P("background-clip");
    internal static readonly CssProperty OutlineStyle = P("outline-style");
    internal static readonly CssProperty OutlineWidth = P("outline-width");
    internal static readonly CssProperty OutlineColor = P("outline-color");
    internal static readonly CssProperty OutlineOffset = P("outline-offset");
    internal static readonly CssProperty TextDecorationStyle = P("text-decoration-style");
    internal static readonly CssProperty TextDecorationColor = P("text-decoration-color");
    private static readonly CssProperty TextFillColor = P("-webkit-text-fill-color");
    internal static readonly CssProperty TextDecorationThickness = P("text-decoration-thickness");
    internal static readonly CssProperty TextDecorationSkipInk = P("text-decoration-skip-ink");
    internal static readonly CssProperty TextUnderlineOffset = P("text-underline-offset");
    internal static readonly CssProperty ObjectFit = P("object-fit");
    internal static readonly CssProperty ObjectPosition = P("object-position");
    internal static readonly CssProperty ImageRendering = P("image-rendering");
    internal static readonly CssProperty AccentColor = P("accent-color");

    internal static readonly CssProperty Filter = P("filter");
    internal static readonly CssProperty BackdropFilter = P("backdrop-filter");
    internal static readonly CssProperty Perspective = P("perspective");
    internal static readonly CssProperty MixBlendMode = P("mix-blend-mode");
    internal static readonly CssProperty Isolation = P("isolation");
    internal static readonly CssProperty MaskImage = P("mask-image");
    internal static readonly CssProperty MaskPositionX = P("-webkit-mask-position-x");
    internal static readonly CssProperty MaskPositionY = P("-webkit-mask-position-y");
    internal static readonly CssProperty MaskSize = P("mask-size");
    internal static readonly CssProperty MaskRepeat = P("mask-repeat");
    internal static readonly CssProperty MaskOrigin = P("mask-origin");
    internal static readonly CssProperty MaskClip = P("mask-clip");
    internal static readonly CssProperty MaskComposite = P("mask-composite");

    private static readonly string[] SideNames = ["top", "right", "bottom", "left"];
    private static readonly CssProperty[] BorderStyles = [.. SideNames.Select(s => P($"border-{s}-style"))];
    private static readonly CssProperty[] BorderColors = [.. SideNames.Select(s => P($"border-{s}-color"))];
    private static readonly CssProperty[] Radii =
    [
        P("border-top-left-radius"),
        P("border-top-right-radius"),
        P("border-bottom-right-radius"),
        P("border-bottom-left-radius"),
    ];

    private static CssProperty P(string name) => CssProperties.Find(name) ?? throw new InvalidOperationException(name);

    internal static bool IsVisible(this ComputedStyle style) => style.Keyword(Visibility) == "visible";

    internal static bool TakesPointer(this ComputedStyle style) => style.IsVisible() && style.Keyword(PointerEvents) != "none";

    internal static float OpacityOf(this ComputedStyle style) =>
        style.Get(Opacity) is CssNumeric value ? (float)Math.Clamp(value.Resolve(style.Lengths, 1), 0, 1) : 1;

    // z-index as an integer; null for auto.
    internal static int? ZIndexOf(this ComputedStyle style) =>
        style.Get(ZIndex) is CssNumericLiteral { Value: var z } ? (int)Math.Clamp(z, int.MinValue, int.MaxValue) : null;

    internal static bool HasTransform(this ComputedStyle style) =>
        style.Get(Transform) is not CssKeyword
        || style.Get(Translate) is not CssKeyword
        || style.Get(Rotate) is not CssKeyword
        || style.Get(Scale) is not CssKeyword;

    // Whether the box holds its absolute and fixed descendants for a filter of its own or of what is behind it.
    internal static bool HasFilter(this ComputedStyle style) =>
        style.Get(Filter) is not CssKeyword || style.Get(BackdropFilter) is not CssKeyword;

    internal static bool HasPerspective(this ComputedStyle style) => style.Get(Perspective) is not CssKeyword;

    internal static bool HasMask(this ComputedStyle style) =>
        style.Get(MaskImage) is not CssKeyword && style.Layers(MaskImage).Any(image => image is not CssKeyword);

    // Such a mask is not drawn, and hiding the box for it would lose more than showing all of it.
    internal static bool NamesMaskElement(this ComputedStyle style) =>
        style.Get(MaskImage) is not CssKeyword
        && style
            .Layers(MaskImage)
            .Any(image => image is CssUrl { Address: var address } && address.AsSpan().TrimStart() is ['#', ..]);

    internal static DisplayBlend BlendOf(this ComputedStyle style) =>
        style.Keyword(MixBlendMode) switch
        {
            "multiply" => DisplayBlend.Multiply,
            "screen" => DisplayBlend.Screen,
            "overlay" => DisplayBlend.Overlay,
            "darken" => DisplayBlend.Darken,
            "lighten" => DisplayBlend.Lighten,
            "color-dodge" => DisplayBlend.ColorDodge,
            "color-burn" => DisplayBlend.ColorBurn,
            "hard-light" => DisplayBlend.HardLight,
            "soft-light" => DisplayBlend.SoftLight,
            "difference" => DisplayBlend.Difference,
            "exclusion" => DisplayBlend.Exclusion,
            "hue" => DisplayBlend.Hue,
            "saturation" => DisplayBlend.Saturation,
            "color" => DisplayBlend.Color,
            "luminosity" => DisplayBlend.Luminosity,
            "plus-lighter" => DisplayBlend.PlusLighter,
            _ => DisplayBlend.Normal,
        };

    internal static MaskComposite CompositeOf(CssValue value) =>
        value is CssKeyword { Name: var name }
            ? name switch
            {
                "subtract" or "source-out" => Painting.MaskComposite.Subtract,
                "intersect" or "source-in" => Painting.MaskComposite.Intersect,
                "exclude" or "xor" => Painting.MaskComposite.Exclude,
                _ => Painting.MaskComposite.Add,
            }
            : Painting.MaskComposite.Add;

    // A list has no more functions than this, and its blurs reach no further together: what they would ask of a host grows
    // with both.
    internal const int MostFilters = 64;
    internal const float MostFilterReach = 1024;

    internal static IReadOnlyList<DisplayFilter> FiltersOf(this ComputedStyle style, CssProperty property)
    {
        if (style.Get(property) is not CssValueList { Items: var functions })
            return [];
        style.Step(Math.Min(functions.Count, MostFilters));
        var filters = new List<DisplayFilter>();
        float left = MostFilterReach / 3;
        float Deviation(CssNumeric value)
        {
            float deviation = (float)value.Resolve(style.Lengths, 0);
            deviation = deviation > 0 ? Math.Min(deviation, left) : 0;
            left -= deviation;
            return deviation;
        }
        for (int i = 0; i < functions.Count && i < MostFilters; i++)
        {
            var function = (CssFunctionValue)functions[i];
            CssValue? argument = function.Arguments is [var first] ? first : null;
            DisplayFilter? filter = null;
            if (function.Name == "blur")
            {
                if (argument is CssNumeric radius && Deviation(radius) is > 0 and var deviation)
                    filter = DisplayFilter.Blurring(deviation);
            }
            else if (argument is CssShadow shadow)
                filter = DisplayFilter.Shadow(
                    (float)shadow.OffsetX.Resolve(style.Lengths, 0),
                    (float)shadow.OffsetY.Resolve(style.Lengths, 0),
                    // As in Chrome, a drop-shadow's blur is the deviation, twice what a box-shadow's gives.
                    Deviation(shadow.Blur),
                    DisplayColor.Of(style.ResolveColor(shadow.Color))
                );
            else
            {
                float amount =
                    argument is CssNumeric number ? (float)number.Resolve(style.Lengths, 1)
                    : function.Name == "hue-rotate" ? 0
                    : 1;
                if (function.Name is "grayscale" or "sepia" or "invert" or "opacity")
                    amount = Math.Clamp(amount, 0, 1);
                else if (function.Name != "hue-rotate")
                    amount = Math.Max(amount, 0);
                if (float.IsFinite(amount))
                    filter = DisplayFilter.OfColors(function.Name, amount);
            }
            if (filter is not null)
                filters.Add(filter);
        }
        return filters;
    }

    internal static bool HasClipPath(this ComputedStyle style) => style.Get(ClipPath) is CssFunctionValue or CssValueList;

    internal static bool HasBackground(this ComputedStyle style) =>
        !style.Color(BackgroundColor).IsTransparent || style.Layers(BackgroundImage).Any(image => image is not CssKeyword);

    internal static bool IsTextClip(CssValue clip) => clip is CssKeyword { Name: "text" };

    internal static DisplayColor TextColor(this ComputedStyle style) => style.Color(TextFillColor);

    internal static DisplayColor DecorationColor(this ComputedStyle style) =>
        style.Get(TextDecorationColor) is CssCurrentColor ? style.TextColor() : style.Color(TextDecorationColor);

    internal static DisplayColor Color(this ComputedStyle style, CssProperty property) =>
        DisplayColor.Of(style.ResolveColor(style.Get(property)));

    // The values of a comma-separated list property, one per layer.
    internal static IReadOnlyList<CssValue> Layers(this ComputedStyle style, CssProperty property)
    {
        if (style.Get(property) is not CssValueList { Separator: CssSeparator.Comma } list)
            return [style.Get(property)];
        style.Step(list.Items.Count);
        return list.Items;
    }

    internal static BorderLineStyle LineStyle(string keyword) =>
        keyword switch
        {
            "solid" => BorderLineStyle.Solid,
            "dashed" => BorderLineStyle.Dashed,
            "dotted" => BorderLineStyle.Dotted,
            "double" => BorderLineStyle.Double,
            "groove" => BorderLineStyle.Groove,
            "ridge" => BorderLineStyle.Ridge,
            "inset" => BorderLineStyle.Inset,
            "outset" => BorderLineStyle.Outset,
            // outline-style: auto draws Chrome's focus ring, a solid line.
            "auto" => BorderLineStyle.Solid,
            _ => BorderLineStyle.None,
        };

    private static readonly CssProperty ColumnRuleStyle = CssProperties.Find("column-rule-style")!;
    private static readonly CssProperty ColumnRuleWidth = CssProperties.Find("column-rule-width")!;
    private static readonly CssProperty ColumnRuleColor = CssProperties.Find("column-rule-color")!;

    internal static BorderSide ColumnRule(this ComputedStyle style)
    {
        BorderLineStyle line = LineStyle(style.Keyword(ColumnRuleStyle));
        float width = style.LineWidth(ColumnRuleWidth);
        return line == BorderLineStyle.None || width <= 0
            ? new BorderSide(0, BorderLineStyle.None, default)
            : new BorderSide(width, line, style.Color(ColumnRuleColor));
    }

    internal static BorderSide Side(this ComputedStyle style, int side, float width)
    {
        BorderLineStyle line = LineStyle(style.Keyword(BorderStyles[side]));
        if (line == BorderLineStyle.None || width <= 0)
            return new BorderSide(0, BorderLineStyle.None, default);
        // Chrome shades a bevel that would take the text's colour from a light grey instead.
        bool isBevel = line is BorderLineStyle.Groove or BorderLineStyle.Ridge or BorderLineStyle.Inset or BorderLineStyle.Outset;
        return new BorderSide(
            width,
            line,
            isBevel && style.Get(BorderColors[side]) is CssCurrentColor
                ? new DisplayColor(238 / 255f, 238 / 255f, 238 / 255f, 1)
                : style.Color(BorderColors[side])
        );
    }

    // The border box's corner radii (CSS Backgrounds 3 §5.3), scaled down together where adjacent ones would overlap
    // (§5.5).
    internal static BoxRadii RadiiOf(this ComputedStyle style, float width, float height)
    {
        Span<float> r = stackalloc float[8];
        for (int i = 0; i < 4; i++)
        {
            if (style.Get(Radii[i]) is CssValueList { Items: [CssNumeric x, CssNumeric y] })
            {
                r[i * 2] = Math.Max(0, (float)x.Resolve(style.Lengths, width));
                r[i * 2 + 1] = Math.Max(0, (float)y.Resolve(style.Lengths, height));
            }
        }
        if (r[0] == 0 && r[2] == 0 && r[4] == 0 && r[6] == 0)
            return default;
        float f = 1;
        f = Fit(f, width, r[0] + r[2]);
        f = Fit(f, width, r[4] + r[6]);
        f = Fit(f, height, r[1] + r[7]);
        f = Fit(f, height, r[3] + r[5]);
        return new BoxRadii(new(r[0] * f, r[1] * f), new(r[2] * f, r[3] * f), new(r[4] * f, r[5] * f), new(r[6] * f, r[7] * f));
    }

    private static float Fit(float f, float side, float sum) => sum > side && sum > 0 ? Math.Min(f, Math.Max(0, side) / sum) : f;

    internal static IReadOnlyList<TextShadow> TextShadows(this ComputedStyle style)
    {
        if (style.Get(TextShadow) is not CssValueList list)
            return [];
        style.Step(list.Items.Count);
        var shadows = new TextShadow[list.Items.Count];
        for (int i = 0; i < shadows.Length; i++)
        {
            var shadow = (CssShadow)list.Items[i];
            shadows[i] = new TextShadow(
                (float)shadow.OffsetX.Resolve(style.Lengths, 0),
                (float)shadow.OffsetY.Resolve(style.Lengths, 0),
                (float)shadow.Blur.Resolve(style.Lengths, 0),
                DisplayColor.Of(style.ResolveColor(shadow.Color))
            );
        }
        return shadows;
    }

    internal static ImageInterpolation Interpolation(this ComputedStyle style) =>
        style.Keyword(ImageRendering) is "pixelated" or "crisp-edges"
            ? ImageInterpolation.NearestNeighbor
            : ImageInterpolation.Smooth;

    // transform, translate, rotate and scale as one matrix about the transform origin, for a border box at (x, y)
    // (CSS Transforms 2 §6): translate, rotate, scale, then the transform list, each later one applied first.
    internal static Matrix3x2 TransformOf(this ComputedStyle style, float x, float y, float width, float height)
    {
        Vector2 origin = new Vector2(x, y) + style.OriginIn(width, height);
        return style.TransformAbout(origin, style.TransformList(width, height), width, height);
    }

    // The transform origin from the corner of a box of a size.
    internal static Vector2 OriginIn(this ComputedStyle style, float width, float height) =>
        style.Get(TransformOrigin) is CssValueList { Items: [CssNumeric x, CssNumeric y, ..] }
            ? new Vector2((float)x.Resolve(style.Lengths, width), (float)y.Resolve(style.Lengths, height))
            : Vector2.Zero;

    // A transform list's matrix with the style's translate, rotate and scale, about a point.
    internal static Matrix3x2 TransformAbout(this ComputedStyle style, Vector2 origin, Matrix3x2 list, float width, float height)
    {
        Matrix3x2 m = Matrix3x2.CreateTranslation(-origin) * list;
        if (style.Get(Scale) is CssValueList { Items: [CssNumeric sx, CssNumeric sy, ..] })
            m *= Matrix3x2.CreateScale(Factor(sx, style), Factor(sy, style));
        if (style.Get(Rotate) is CssNumeric angle)
            m *= Matrix3x2.CreateRotation(Radians(angle, style));
        if (style.Get(Translate) is CssValueList { Items: [CssNumeric tx, CssNumeric ty, ..] })
            m *= Matrix3x2.CreateTranslation((float)tx.Resolve(style.Lengths, width), (float)ty.Resolve(style.Lengths, height));
        return m * Matrix3x2.CreateTranslation(origin);
    }

    // The transform property's own matrix, about the box's corner, for a border box of that size.
    internal static Matrix3x2 TransformList(this ComputedStyle style, float width, float height)
    {
        if (style.Get(Transform) is not CssValueList functions)
            return Matrix3x2.Identity;
        if (style.TransformMatrix is { } kept && (kept.AnySize || kept.Width == width && kept.Height == height))
            return kept.Matrix;
        Matrix3x2 m = Matrix3x2.Identity;
        bool anySize = true;
        for (int i = functions.Items.Count - 1; i >= 0; i--)
        {
            if (i % FunctionsPerStep == 0)
                style.Step(Math.Min(functions.Items.Count, FunctionsPerStep));
            var function = (CssFunctionValue)functions.Items[i];
            foreach (CssValue argument in function.Arguments)
                anySize &= argument is not CssNumeric { HasPercent: true };
            m *= Function(function, style, width, height);
        }
        style.TransformMatrix = (width, height, anySize, m);
        return m;
    }

    // A long list tells the meter of so many of its functions at a time.
    private const int FunctionsPerStep = 1024;

    private static Matrix3x2 Function(CssFunctionValue function, ComputedStyle style, float width, float height)
    {
        IReadOnlyList<CssValue> a = function.Arguments;
        float Length(int i, float basis) => (float)((CssNumeric)a[i]).Resolve(style.Lengths, basis);
        float Number(int i) => Factor((CssNumeric)a[i], style);
        float Angle(int i) => Radians((CssNumeric)a[i], style);
        return function.Name switch
        {
            "matrix" => new Matrix3x2(Number(0), Number(1), Number(2), Number(3), Number(4), Number(5)),
            "translate" => Matrix3x2.CreateTranslation(Length(0, width), a.Count > 1 ? Length(1, height) : 0),
            "translatex" => Matrix3x2.CreateTranslation(Length(0, width), 0),
            "translatey" => Matrix3x2.CreateTranslation(0, Length(0, height)),
            "translate3d" => Matrix3x2.CreateTranslation(Length(0, width), Length(1, height)),
            "scale" => Matrix3x2.CreateScale(Number(0), a.Count > 1 ? Number(1) : Number(0)),
            "scalex" => Matrix3x2.CreateScale(Number(0), 1),
            "scaley" => Matrix3x2.CreateScale(1, Number(0)),
            "scale3d" => Matrix3x2.CreateScale(Number(0), Number(1)),
            "rotate" or "rotatez" => Matrix3x2.CreateRotation(Angle(0)),
            "skew" => Matrix3x2.CreateSkew(Angle(0), a.Count > 1 ? Angle(1) : 0),
            "skewx" => Matrix3x2.CreateSkew(Angle(0), 0),
            "skewy" => Matrix3x2.CreateSkew(0, Angle(0)),
            // translatez and scalez have no 2D effect.
            _ => Matrix3x2.Identity,
        };
    }

    // A number, or a percentage as a factor (150% is 1.5).
    private static float Factor(CssNumeric value, ComputedStyle style) =>
        value.IsLiteral(out double v, out CssUnit unit) && unit == CssUnit.Percent
            ? (float)(v / 100)
            : (float)value.Resolve(style.Lengths, 1);

    private static float Radians(CssNumeric angle, ComputedStyle style) =>
        (float)(angle.Resolve(style.Lengths, 0) * Math.PI / 180);

    // Whether each line of an inline box has all of its background, borders and padding.
    internal static bool ClonesDecorations(this ComputedStyle style) => style.Keyword(BoxDecorationBreak) == "clone";

    // clip: rect(), whose edges are measured from the top and the left of the border box; null for auto.
    internal static DisplayRect? ClipRectOf(this ComputedStyle style, DisplayRect box)
    {
        if (style.Get(Clip) is not CssFunctionValue { Arguments: [var top, var right, var bottom, var left] })
            return null;
        float Edge(CssValue value, float whole) => value is CssNumeric length ? (float)length.Resolve(style.Lengths, 0) : whole;
        (float x, float y) = (Edge(left, 0), Edge(top, 0));
        return new DisplayRect(
            box.X + x,
            box.Y + y,
            Math.Max(0, Edge(right, box.Width) - x),
            Math.Max(0, Edge(bottom, box.Height) - y)
        );
    }

    // The box a shape of clip-path is measured against: the border box where none is named, and for an inline box.
    private static DisplayRect ClipPathBox(LayoutBox box, DisplayRect border)
    {
        (BoxEdges line, BoxEdges pad) = (box.Border, box.Padding);
        return box.Style.Get(ClipPath) is not CssValueList { Items: [_, CssKeyword named] } || box.Kind == BoxKind.Inline
            ? border
            : named.Name switch
            {
                "padding-box" => border.Inflate(-line.Top, -line.Right, -line.Bottom, -line.Left),
                "content-box" or "fill-box" => border.Inflate(
                    -line.Top - pad.Top,
                    -line.Right - pad.Right,
                    -line.Bottom - pad.Bottom,
                    -line.Left - pad.Left
                ),
                "margin-box" => border.Inflate(box.Margin.Top, box.Margin.Right, box.Margin.Bottom, box.Margin.Left),
                _ => border,
            };
    }

    // The shape of a box's clip-path; null for none or a box keyword alone (which clips nothing a border box shows).
    internal static PushClipItem? ClipPathOf(this LayoutBox of, HtmlElement? element, DisplayRect border)
    {
        ComputedStyle style = of.Style;
        if (!style.HasClipPath())
            return null;
        DisplayRect box = ClipPathBox(of, border);
        CssValue value = style.Get(ClipPath);
        if (value is CssValueList { Items: [CssFunctionValue first, ..] })
            value = first;
        return value switch
        {
            CssFunctionValue { Name: "inset" } inset => Inset(style, element, inset, box),
            CssFunctionValue { Name: "circle" or "ellipse" } round => Round(style, element, round, box),
            CssFunctionValue { Name: "polygon" or "path" } shape => new PushClipItem(
                element,
                DisplayShape.Of(shape, style.Lengths, box)
            ),
            _ => null,
        };
    }

    private static PushClipItem Round(ComputedStyle style, HtmlElement? element, CssFunctionValue round, DisplayRect box)
    {
        CssPosition at = round.Arguments.Count > 1 ? (CssPosition)round.Arguments[1] : CssPosition.Center;
        double x = at.X.Resolve(style.Lengths, box.Width);
        double y = at.Y.Resolve(style.Lengths, box.Height);
        IReadOnlyList<CssValue> radii = ((CssValueList)round.Arguments[0]).Items;
        double[] beside = [Math.Abs(x), Math.Abs(box.Width - x)];
        double[] above = [Math.Abs(y), Math.Abs(box.Height - y)];
        double width,
            height;
        if (radii is [var radius])
            width = height = Radius(
                radius,
                [.. beside, .. above],
                Math.Sqrt((double)box.Width * box.Width + (double)box.Height * box.Height) / Math.Sqrt(2)
            );
        else
            (width, height) = (Radius(radii[0], beside, box.Width), Radius(radii[1], above, box.Height));
        var corner = new CornerRadius((float)width, (float)height);
        return new PushClipItem(
            element,
            new DisplayRect((float)(box.X + x - width), (float)(box.Y + y - height), (float)(2 * width), (float)(2 * height)),
            new BoxRadii(corner, corner, corner, corner)
        );

        double Radius(CssValue value, double[] sides, double basis) =>
            value switch
            {
                CssNumeric number => Math.Clamp(number.Resolve(style.Lengths, basis), 0, 1e7),
                CssKeyword { Name: "farthest-side" } => sides.Max(),
                _ => sides.Min(),
            };
    }

    private static PushClipItem Inset(ComputedStyle style, HtmlElement? element, CssFunctionValue inset, DisplayRect box)
    {
        var offsets = (CssValueList)inset.Arguments[0];
        float Edge(int i, float basis) => (float)((CssNumeric)offsets.Items[i]).Resolve(style.Lengths, basis);
        float top = Edge(0, box.Height);
        float right = Edge(1, box.Width);
        float bottom = Edge(2, box.Height);
        float left = Edge(3, box.Width);
        var bounds = new DisplayRect(
            box.X + left,
            box.Y + top,
            Math.Max(0, box.Width - left - right),
            Math.Max(0, box.Height - top - bottom)
        );
        BoxRadii radii = default;
        if (inset.Arguments is [_, CssValueList { Items.Count: 4 } round])
            radii = InsetRadii(round, style, bounds.Width, bounds.Height);
        return new PushClipItem(element, bounds, radii);
    }

    private static BoxRadii InsetRadii(CssValueList corners, ComputedStyle style, float width, float height)
    {
        var r = new CornerRadius[4];
        for (int i = 0; i < 4; i++)
            if (corners.Items[i] is CssValueList { Items: [CssNumeric x, CssNumeric y] })
                r[i] = new((float)x.Resolve(style.Lengths, width), (float)y.Resolve(style.Lengths, height));
        return new BoxRadii(r[0], r[1], r[2], r[3]);
    }
}
