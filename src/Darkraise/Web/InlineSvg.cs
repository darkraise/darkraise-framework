using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>
/// D13: an inline <c>svg</c> element written as an SVG document for the host's rasterizer. Each SVG element's computed
/// <c>fill</c>, <c>stroke</c>, <c>stroke-width</c>, <c>opacity</c> and <c>color</c> are written as presentation
/// attributes (the root's opacity is its box's, which layout paints), with the other stroke, fill rule and opacity
/// properties where they differ from what the element is in and the colours of gradient stops. A colour's alpha is
/// written as an opacity, and a dash as a number of user units. The place and size its style gives it are written as the
/// attributes of the same names and a matrix, and <c>display</c> and <c>visibility</c> where they hide
/// it, so the page's style sheets reach a rasterizer that reads no CSS; <c>style</c> and <c>class</c> attributes and
/// <c>style</c>, <c>script</c> and <c>foreignObject</c> elements are left out. A <c>text</c> element becomes a group of the
/// outlines of its letters (<see cref="WriteText"/>), and a <c>use</c> element one of a copy of what it names
/// (<see cref="WriteUse"/>). The HTML parser lower-cases names; the HTML standard's tables give SVG's back.
/// </summary>
internal sealed partial class InlineSvg
{
    private const string XlinkNamespace = "http://www.w3.org/1999/xlink";

    private const int CharactersPerStep = 64;

    private readonly StringBuilder _builder = new();
    private readonly HtmlElement _root;
    private readonly StyleEngine _styles;
    private readonly SvgTextOutlines _text;
    private readonly SvgTargets _targets;
    private readonly SvgFiles _files;
    private readonly float _width;
    private readonly float _height;
    private readonly List<string> _issues;

    // The shapes, read when an element is moved about its own box.
    private SvgDrawing? _drawing;

    private InlineSvg(
        HtmlElement root,
        StyleEngine styles,
        SvgTextOutlines text,
        SvgTargets targets,
        SvgFiles files,
        float width,
        float height,
        List<string> issues
    ) =>
        (_root, _styles, _text, _targets, _files, _width, _height, _issues) = (
            root,
            styles,
            text,
            targets,
            files,
            width,
            height,
            issues
        );

    private static readonly CssProperty[] Paint =
    [
        CssProperties.Find("fill")!,
        CssProperties.Find("stroke")!,
        CssProperties.Find("stroke-width")!,
        CssProperties.Find("opacity")!,
        CssProperties.Find("color")!,
    ];

    // Inherited, so each is written only where it is not what the element around has.
    private static readonly CssProperty[] Handed =
    [
        .. "fill-opacity stroke-opacity fill-rule clip-rule stroke-linecap stroke-linejoin stroke-miterlimit stroke-dasharray stroke-dashoffset"
            .Split(' ')
            .Select(name => CssProperties.Find(name)!),
    ];

    private static readonly string[] HandedAtFirst = ["1", "1", "nonzero", "nonzero", "butt", "miter", "4", "none", "0"];

    private static readonly CssProperty Fill = CssProperties.Find("fill")!;

    private static readonly CssProperty Stroke = CssProperties.Find("stroke")!;

    private static readonly CssProperty StrokeWidth = CssProperties.Find("stroke-width")!;

    private static readonly CssProperty OverflowX = CssProperties.Find("overflow-x")!;

    private static readonly CssProperty DashArray = CssProperties.Find("stroke-dasharray")!;

    private static readonly CssProperty FillRule = CssProperties.Find("fill-rule")!;

    private static readonly CssProperty StopColor = CssProperties.Find("stop-color")!;

    private static readonly CssProperty StopOpacity = CssProperties.Find("stop-opacity")!;

    private static readonly CssProperty ClipPath = CssProperties.Find("clip-path")!;

    private static readonly SearchValues<char> Escaped = SearchValues.Create("&<>\"\t\n\r");

    private static readonly CssProperty Display = CssProperties.Find("display")!;

    private static readonly CssProperty Visibility = CssProperties.Find("visibility")!;

    // At the first vertex of a line, at those between, and at its last.
    private static readonly CssProperty[] Markers =
    [
        CssProperties.Find("marker-start")!,
        CssProperties.Find("marker-mid")!,
        CssProperties.Find("marker-end")!,
    ];

    private static readonly HashSet<string> PaintNames =
    [
        .. Paint.Select(property => property.Name),
        .. Handed.Select(property => property.Name),
        StopColor.Name,
        StopOpacity.Name,
        ClipPath.Name,
        .. Markers.Select(property => property.Name),
        Display.Name,
        Visibility.Name,
    ];

    private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal)
    {
        "style",
        "script",
        "foreignobject",
        "tspan",
        "textpath",
    };

    // HTML §13.2.6.5, "adjust SVG attributes" and the SVG tag names of the rules for parsing tokens in foreign content.
    private static readonly Dictionary<string, string> ElementNames = Table(
        "altGlyph altGlyphDef altGlyphItem animateColor animateMotion animateTransform clipPath feBlend feColorMatrix "
            + "feComponentTransfer feComposite feConvolveMatrix feDiffuseLighting feDisplacementMap feDistantLight "
            + "feDropShadow feFlood feFuncA feFuncB feFuncG feFuncR feGaussianBlur feImage feMerge feMergeNode "
            + "feMorphology feOffset fePointLight feSpecularLighting feSpotLight feTile feTurbulence foreignObject glyphRef "
            + "linearGradient radialGradient textPath"
    );

    private static readonly Dictionary<string, string> AttributeNames = Table(
        "attributeName attributeType baseFrequency baseProfile calcMode clipPathUnits diffuseConstant edgeMode "
            + "filterUnits glyphRef gradientTransform gradientUnits kernelMatrix kernelUnitLength keyPoints keySplines "
            + "keyTimes lengthAdjust limitingConeAngle markerHeight markerUnits markerWidth maskContentUnits maskUnits "
            + "numOctaves pathLength patternContentUnits patternTransform patternUnits pointsAtX pointsAtY pointsAtZ "
            + "preserveAlpha preserveAspectRatio primitiveUnits refX refY repeatCount repeatDur requiredExtensions "
            + "requiredFeatures specularConstant specularExponent spreadMethod startOffset stdDeviation stitchTiles "
            + "surfaceScale systemLanguage tableValues targetX targetY textLength viewBox viewTarget xChannelSelector "
            + "yChannelSelector zoomAndPan"
    );

    /// <summary>
    /// Serializes <paramref name="svg"/>, its size set to the drawn content box. The text ends early, past
    /// <see cref="SvgDocument.MaxBytes"/> characters, when it is longer than a document may be.
    /// </summary>
    /// <param name="svg">The outer svg element.</param>
    /// <param name="styles">The page's style engine.</param>
    /// <param name="text">The outlines of the page's svg text.</param>
    /// <param name="targets">The page's svg elements by id.</param>
    /// <param name="files">The files that the page's use elements name.</param>
    /// <param name="width">The content box's width in CSS pixels.</param>
    /// <param name="height">The content box's height in CSS pixels.</param>
    /// <param name="issues">Gets what the document leaves out, for the page's report.</param>
    internal static string Serialize(
        HtmlElement svg,
        StyleEngine styles,
        SvgTextOutlines text,
        SvgTargets targets,
        SvgFiles files,
        float width,
        float height,
        List<string> issues
    ) => new InlineSvg(svg, styles, text, targets.In(svg), files, width, height, issues).Write();

    private string Write()
    {
        _builder.Append("<svg xmlns=\"").Append(SvgDocument.Namespace).Append("\" xmlns:xlink=\"").Append(XlinkNamespace);
        _builder.Append('"');
        Attribute("width", Number(Math.Max(0, _width)));
        Attribute("height", Number(Math.Max(0, _height)));
        var size = new Vector2(_width, _height);
        string[] handed = WriteAttributes(_root, _styles.GetComputedStyle(_root), size, HandedAtFirst);
        _builder.Append('>');
        Vector2 view = ViewIn(_root, _width, _height);
        WriteChildren(_root, view, handed, depth: 1);
        WriteNamed(view, handed);
        _builder.Append("</svg>");
        return _builder.ToString();
    }

    // The size percentages are of inside an svg element of a size.
    private static Vector2 ViewIn(HtmlElement svg, float width, float height) =>
        SvgReader.View(svg.GetAttributeValue("viewBox"), svg.GetAttributeValue("preserveAspectRatio"), width, height)?.Size
        ?? new Vector2(width, height);

    private static Vector2 ViewIn(HtmlElement svg, ComputedStyle style, Vector2 outer)
    {
        float Length(string name, float whole) => SvgReader.Length(svg.GetAttributeValue(name), whole, style.FontSize) ?? whole;
        return ViewIn(svg, Length("width", outer.X), Length("height", outer.Y));
    }

    private void WriteChildren(HtmlElement parent, Vector2 view, string[] handed, int depth)
    {
        if (depth >= WebLimits.MaxTreeDepth)
            return;
        for (HtmlNode? node = parent.FirstChild; node is not null; node = node.NextSibling)
        {
            if (_builder.Length > SvgDocument.MaxBytes)
                return;
            _styles.Meter?.Step(1);
            if (node is HtmlTextNode text)
            {
                _styles.Meter?.Step(text.Text.Length / CharactersPerStep);
                _builder.Append(Escape(text.Text, attribute: false));
                continue;
            }
            if (node is HtmlElement element && element.LocalName is not ("symbol" or "marker" or "pattern" or "mask"))
                WriteElement(element, view, handed, depth);
        }
    }

    // Writes an element of the svg, or the one a use element names.
    private void WriteElement(HtmlElement element, Vector2 view, string[] handed, int depth, HtmlElement? use = null)
    {
        if (depth > WebLimits.MaxTreeDepth || Skipped.Contains(element.LocalName) || !IsName(element.LocalName))
            return;
        if (IsPastCopies())
            return;
        ComputedStyle style = StyleOf(element);
        if (!_isMasked && MaskOf(element, style) is { } mask && OpenMask(mask, element, style, view, handed, depth))
        {
            _isMasked = true;
            WriteElement(element, view, handed, depth, use);
            _builder.Append("</g>");
            return;
        }
        ReportEffects(element, style);
        _isMasked = false;
        if (element.LocalName == "text")
            WriteText(element, style, view, handed);
        else if (element.LocalName == "use")
            WriteUse(element, style, view, handed, depth);
        else
        {
            bool sized = use is not null && element.LocalName is "symbol" or "svg";
            string name = element.LocalName == "symbol" ? "svg" : ElementName(element.LocalName);
            bool marked = HasMarkers(element, style);
            HtmlElement? pattern = PatternOf(element, style);
            bool grouped = marked || pattern is not null;
            if (grouped)
                OpenGroup(element, style, view);
            if (pattern is not null)
                WritePattern(pattern, element, style, view, handed, depth);
            _isFilled = pattern is not null;
            _builder.Append('<').Append(name);
            string[] own = WriteAttributes(element, style, view, handed, sized, grouped);
            _isFilled = false;
            Vector2 inner = view;
            if (sized && use is not null)
            {
                Vector2 size = SizeOf(element, style, use, view);
                Attribute("width", Number(Math.Max(0, size.X)));
                Attribute("height", Number(Math.Max(0, size.Y)));
                inner = ViewIn(element, size.X, size.Y);
            }
            else if (element.LocalName == "svg")
                inner = ViewIn(element, style, view);
            _builder.Append('>');
            (ComputedStyle? around, Matrix3x2? clip) = (_around, _clip);
            _around = around is null ? null : style;
            _clip = element.LocalName == "clippath" ? Matrix3x2.Identity : null;
            WriteChildren(element, inner, own, depth + 1);
            (_around, _clip) = (around, clip);
            _builder.Append("</").Append(name).Append('>');
            if (marked)
                WriteMarkers(element, style, view, handed, depth);
            if (grouped)
                _builder.Append("</g>");
        }
    }

    // The rasterizer knows no effects. The root's are its box's, which layout paints.
    private void ReportEffects(HtmlElement element, ComputedStyle style)
    {
        if (
            style.Get(PaintStyles.Filter) is not CssKeyword
            || element.GetAttributeValue("filter")?.Trim() is not (null or "" or "none")
        )
            Report("The filter of an element inside an SVG is not drawn.");
        if (style.BlendOf() != DisplayBlend.Normal)
            Report("The mix-blend-mode of an element inside an SVG is not drawn.");
        if (style.Layers(PaintStyles.MaskImage).Any(image => image is CssGradient or CssUrl { Address: not ['#', ..] }))
            Report("The mask-image of an element inside an SVG is not drawn.");
    }

    private void Report(string issue)
    {
        if (!_issues.Contains(issue))
            _issues.Add(issue);
    }

    // Writes an element's attributes, inside an element that wrote the given values of Handed; what its own children are in.
    // One in a group of its own leaves its place, clip and opacity to that.
    private string[] WriteAttributes(
        HtmlElement element,
        ComputedStyle style,
        Vector2 view,
        string[] handed,
        bool sized = false,
        bool grouped = false
    )
    {
        bool root = element == _root;
        bool moves = !root && (SvgGeometry.Moves(style) || _clip is { IsIdentity: false });
        // SvgDrawing's length of the outline has scaled the dashes: a rasterizer that reads pathLength would do it again.
        bool scalesDashes = DashScale(element, style) != 1;
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            _styles.Meter?.Step(1 + attribute.Value.Length / CharactersPerStep);
            string name = attribute.Name;
            if (
                name is "style" or "class" or "xmlns" or "mask"
                || element.LocalName == "text" && name is not ("id" or "transform")
                || PaintNames.Contains(name)
                || name == "pathlength" && scalesDashes
                || (root || sized) && name is "width" or "height"
                || element.LocalName == "use" && UsePlacing.Contains(name)
                || name == "id" && _isCopy
                || (moves || grouped) && name == "transform"
                || !root
                    && CssProperties.Find(name) is { } geometry
                    && SvgGeometry.TryLength(style, element.LocalName, geometry, view, out _)
                || !Writable(name)
            )
                continue;
            if (name == "id")
                _ids.Add(attribute.Value);
            else if (name is "href" or "xlink:href" && element.LocalName is "lineargradient" or "radialgradient")
                Name(attribute.Value.Trim());
            Attribute(AttributeName(name), attribute.Value);
        }
        foreach (CssProperty property in Paint)
            if (!((root || grouped) && property == Opacity))
                Attribute(property.Name, PaintText(style, property));
        handed = WriteHanded(element, style, view, handed);
        if (element.LocalName == "stop")
        {
            CssColor color = style.ResolveColor(style.Get(StopColor));
            Attribute(StopColor.Name, Opaque(color));
            Attribute(StopOpacity.Name, Number(OpacityOf(style, StopOpacity) * AlphaOf(color)));
        }
        if (!grouped && style.Get(ClipPath) is CssUrl)
            Attribute(ClipPath.Name, PaintText(style, ClipPath));
        if (root)
            return handed;
        foreach (CssProperty property in SvgGeometry.Lengths)
            if (
                element.LocalName != "use"
                && SvgGeometry.TryLength(style, element.LocalName, property, view, out float? length)
                && length is { } value
            )
                Attribute(property.Name, Number(value));
        if (moves && !grouped)
            Transform(MatrixOf(element, style, view) * (_clip ?? Matrix3x2.Identity));
        if (style.Get(Display) is CssKeyword { Name: "none" })
            Attribute(Display.Name, "none");
        // A part of what is hidden can be visible again.
        if (!IsVisible(style) || !IsVisibleAround(element))
            Attribute(Visibility.Name, PaintText(style, Visibility));
        return handed;
    }

    private void Transform(Matrix3x2 m)
    {
        if (!m.IsIdentity && float.IsFinite(m.GetDeterminant() + m.M31 + m.M32))
            Attribute(
                "transform",
                $"matrix({Number(m.M11)} {Number(m.M12)} {Number(m.M21)} {Number(m.M22)} {Number(m.M31)} {Number(m.M32)})"
            );
    }

    private string[] WriteHanded(HtmlElement element, ComputedStyle style, Vector2 view, string[] handed, bool isText = false)
    {
        string[] own = handed;
        for (int i = 0; i < Handed.Length; i++)
        {
            // Letters are filled by their own outlines' winding, whatever fill-rule says.
            string text =
                _cutsFill && Handed[i].Name == "clip-rule" ? PaintText(style, FillRule)
                : isText && Handed[i].Name is "fill-rule" or "clip-rule" ? "nonzero"
                : HandedText(element, style, Handed[i], view);
            if (text == own[i])
                continue;
            if (own == handed)
                own = [.. handed];
            own[i] = text;
            Attribute(Handed[i].Name, text);
        }
        return own;
    }

    private string HandedText(HtmlElement element, ComputedStyle style, CssProperty property, Vector2 view)
    {
        switch (property.Name)
        {
            case "fill-opacity":
                return Number(OpacityOf(style, property) * AlphaOf(style, Fill));
            case "stroke-opacity":
                return Number(OpacityOf(style, property) * AlphaOf(style, Stroke));
            case "stroke-dashoffset" when style.Get(property) is CssNumeric offset:
                return Number(UserUnits(offset, style, view) * DashScale(element, style));
            case "stroke-dasharray" when style.Get(property) is CssValueList list:
                float scale = DashScale(element, style);
                _styles.Meter?.Step(list.Items.Count);
                float[] dashes = [.. list.Items.Select(dash => UserUnits((CssNumeric)dash, style, view) * scale)];
                if (!(dashes.Sum() is > 0 and < float.PositiveInfinity))
                    return "none";
                string text = string.Join(',', dashes.Select(Number));
                return dashes.Length % 2 == 0 ? text : $"{text},{text}";
            default:
                return PaintText(style, property);
        }
    }

    private static float UserUnits(CssNumeric length, ComputedStyle style, Vector2 view) =>
        (float)length.Resolve(style.Lengths, SvgGeometry.Basis("stroke-width", view));

    // SVG 2 §9.6: dashes are measured along a path of the length its pathLength gives it.
    private float DashScale(HtmlElement element, ComputedStyle style)
    {
        if (
            style.Get(DashArray) is not CssValueList
            || SvgReader.Length(element.GetAttributeValue("pathLength"), 0, 0) is not { } length
            || !(length > 0)
            || Drawing.LengthOf(element) is not { } drawn
        )
            return 1;
        return drawn / length;
    }

    private static float OpacityOf(ComputedStyle style, CssProperty property) =>
        style.Get(property) is CssNumeric value ? (float)Math.Clamp(value.Resolve(style.Lengths, 1), 0, 1) : 1;

    private float AlphaOf(ComputedStyle style, CssProperty paint)
    {
        (CssValue value, ComputedStyle from) = PaintOf(style, paint);
        return value is CssColorValue color ? AlphaOf(from.ResolveColor(color)) : 1;
    }

    // The value a paint has: context-fill and context-stroke are those of the shape a marker stands on.
    private (CssValue Value, ComputedStyle From) PaintOf(ComputedStyle style, CssProperty property)
    {
        CssValue value = style.Get(property);
        for (
            MarkedShape? shape = _marked;
            value is CssKeyword { Name: "context-fill" or "context-stroke" } context;
            shape = shape.Outer
        )
        {
            if (shape is null)
                return (CssKeyword.None, style);
            style = shape.Style;
            value = style.Get(context.Name == "context-fill" ? Fill : Stroke);
        }
        return (value, style);
    }

    private static float AlphaOf(CssColor color) => (float)Math.Round(color.ToBytes().A / 255.0, 3);

    // Direct2D's SVG knows no colour with an alpha.
    private static string Opaque(CssColor color) => (color with { A = 1 }).ToString();

    private SvgDrawing Drawing => _drawing ??= new SvgDrawing(_root, _styles, _width, _height, SvgDrawing.MaxPoints);

    private Matrix3x2 MatrixOf(HtmlElement element, ComputedStyle style, Vector2 view)
    {
        _styles.Meter?.Step(1 + (element.GetAttributeValue("transform")?.Length ?? 0) / CharactersPerStep);
        if (SvgGeometry.IsAboutOwnBox(style))
        {
            if (Drawing.TransformOf(element) is { } own)
                return own;
            if (element.LocalName == "use")
                Report("transform-box: fill-box has no box for an SVG use element.");
            else if (_around is not null)
                Report("transform-box: fill-box has no box inside an SVG use element.");
        }
        return SvgGeometry.Transform(style, SvgReader.Transform(element.GetAttributeValue("transform")), view, null);
    }

    private static bool IsVisible(ComputedStyle style) => style.Get(Visibility) is CssKeyword { Name: "visible" };

    private bool IsVisibleAround(HtmlElement element) =>
        _around is { } around
            ? IsVisible(around)
            : FlatTree.Parent(element) is not { } parent || IsVisible(Styles.GetComputedStyle(parent));

    // The host's rasterizer is given a paint server's address unquoted.
    private string PaintText(ComputedStyle style, CssProperty property)
    {
        (CssValue value, style) = PaintOf(style, property);
        if (property == Fill && _isFilled)
            return "none";
        if (value is CssUrl url)
        {
            if (PatternAt(url.Address) is not null)
            {
                // A group's fill is only handed on.
                if (property == Stroke && !_cutsFill)
                    Report(PatternIsFillOnly);
                return "none";
            }
            Name(url.Address);
            return $"url({url.Address})";
        }
        return value is CssColorValue ? Opaque(style.ResolveColor(value)) : CssValueWriter.Write(property, value, style);
    }

    // An attribute XML can hold: a name, unprefixed or in the xlink or xml namespace.
    private static bool Writable(string name)
    {
        int colon = name.IndexOf(':');
        if (colon < 0)
            return IsName(name);
        return name[..colon] is "xlink" or "xml" && IsName(name[(colon + 1)..]);
    }

    private static bool IsName(string name)
    {
        try
        {
            XmlConvert.VerifyNCName(name);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private void Attribute(string name, string value) =>
        _builder.Append(' ').Append(name).Append("=\"").Append(Escape(value, attribute: true)).Append('"');

    private static string Escape(string text, bool attribute)
    {
        if (text.AsSpan().IndexOfAny(Escaped) < 0)
            return text;
        var builder = new StringBuilder(text.Length + 16);
        foreach (char c in text)
        {
            builder.Append(
                c switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '"' when attribute => "&quot;",
                    '\t' when attribute => "&#9;",
                    '\n' when attribute => "&#10;",
                    '\r' => "&#13;",
                    _ => c.ToString(),
                }
            );
        }
        return builder.ToString();
    }

    private static string Number(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>SVG's spelling of an element name the parser lowered.</summary>
    internal static string ElementName(string name) => ElementNames.GetValueOrDefault(name, name);

    /// <summary>SVG's spelling of an attribute name the parser lowered.</summary>
    internal static string AttributeName(string name) => AttributeNames.GetValueOrDefault(name, name);

    private static Dictionary<string, string> Table(string names) =>
        names.Split(' ').ToDictionary(name => name.ToLowerInvariant(), name => name, StringComparer.Ordinal);
}
