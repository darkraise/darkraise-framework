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
/// attributes (the root's opacity is its box's, which layout paints), the place and size its style gives it as the
/// attributes of the same names and a matrix, and <c>display</c> and <c>visibility</c> where they hide
/// it, so the page's style sheets reach a rasterizer that reads no CSS; <c>style</c> and <c>class</c> attributes and
/// <c>style</c>, <c>script</c>, <c>foreignObject</c> and <c>text</c> elements are left out. The HTML parser lower-cases names; the HTML standard's tables give SVG's back.
/// </summary>
internal sealed class InlineSvg
{
    private const string XlinkNamespace = "http://www.w3.org/1999/xlink";

    private const int CharactersPerStep = 64;

    private readonly StringBuilder _builder = new();
    private readonly HtmlElement _root;
    private readonly StyleEngine _styles;
    private readonly float _width;
    private readonly float _height;
    private readonly List<string> _issues;

    // The shapes, read when an element is moved about its own box.
    private SvgDrawing? _drawing;

    private InlineSvg(HtmlElement root, StyleEngine styles, float width, float height, List<string> issues) =>
        (_root, _styles, _width, _height, _issues) = (root, styles, width, height, issues);

    private static readonly CssProperty[] Paint =
    [
        CssProperties.Find("fill")!,
        CssProperties.Find("stroke")!,
        CssProperties.Find("stroke-width")!,
        CssProperties.Find("opacity")!,
        CssProperties.Find("color")!,
    ];

    private static readonly SearchValues<char> Escaped = SearchValues.Create("&<>\"\t\n\r");

    private static readonly CssProperty Display = CssProperties.Find("display")!;

    private static readonly CssProperty Visibility = CssProperties.Find("visibility")!;

    private static readonly HashSet<string> PaintNames =
    [
        .. Paint.Select(property => property.Name),
        Display.Name,
        Visibility.Name,
    ];

    private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal) { "style", "script", "foreignobject", "text" };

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
    /// <param name="width">The content box's width in CSS pixels.</param>
    /// <param name="height">The content box's height in CSS pixels.</param>
    /// <param name="issues">Gets what the document leaves out, for the page's report.</param>
    internal static string Serialize(HtmlElement svg, StyleEngine styles, float width, float height, List<string> issues) =>
        new InlineSvg(svg, styles, width, height, issues).Write();

    private string Write()
    {
        _builder.Append("<svg xmlns=\"").Append(SvgDocument.Namespace).Append("\" xmlns:xlink=\"").Append(XlinkNamespace);
        _builder.Append('"');
        Attribute("width", Number(Math.Max(0, _width)));
        Attribute("height", Number(Math.Max(0, _height)));
        WriteAttributes(_root, default);
        _builder.Append('>');
        WriteChildren(_root, ViewIn(_root, _width, _height), depth: 1);
        _builder.Append("</svg>");
        return _builder.ToString();
    }

    // The size percentages are of inside an svg element of a size.
    private static Vector2 ViewIn(HtmlElement svg, float width, float height) =>
        SvgReader.View(svg.GetAttributeValue("viewBox"), svg.GetAttributeValue("preserveAspectRatio"), width, height)?.Size
        ?? new Vector2(width, height);

    private Vector2 ViewIn(HtmlElement svg, Vector2 outer)
    {
        double fontSize = _styles.GetComputedStyle(svg).FontSize;
        float Length(string name, float whole) => SvgReader.Length(svg.GetAttributeValue(name), whole, fontSize) ?? whole;
        return ViewIn(svg, Length("width", outer.X), Length("height", outer.Y));
    }

    private void WriteChildren(HtmlElement parent, Vector2 view, int depth)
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
            if (node is not HtmlElement element)
                continue;
            if (Skipped.Contains(element.LocalName))
            {
                if (element.LocalName == "text")
                    Report("SVG text is not shown.");
                continue;
            }
            if (!IsName(element.LocalName))
                continue;
            string name = ElementName(element.LocalName);
            _builder.Append('<').Append(name);
            WriteAttributes(element, view);
            _builder.Append('>');
            WriteChildren(element, element.LocalName == "svg" ? ViewIn(element, view) : view, depth + 1);
            _builder.Append("</").Append(name).Append('>');
        }
    }

    private void Report(string issue)
    {
        if (!_issues.Contains(issue))
            _issues.Add(issue);
    }

    private void WriteAttributes(HtmlElement element, Vector2 view)
    {
        bool root = element == _root;
        ComputedStyle style = _styles.GetComputedStyle(element);
        bool moves = !root && SvgGeometry.Moves(style);
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            _styles.Meter?.Step(1 + attribute.Value.Length / CharactersPerStep);
            string name = attribute.Name;
            if (
                name is "style" or "class" or "xmlns"
                || PaintNames.Contains(name)
                || (root && name is "width" or "height")
                || moves && name == "transform"
                || !root
                    && CssProperties.Find(name) is { } geometry
                    && SvgGeometry.TryLength(style, element.LocalName, geometry, view, out _)
                || !Writable(name)
            )
                continue;
            Attribute(AttributeName(name), attribute.Value);
        }
        foreach (CssProperty property in Paint)
            if (!(root && property.Name == "opacity"))
                Attribute(property.Name, PaintText(style, property));
        if (root)
            return;
        foreach (CssProperty property in SvgGeometry.Lengths)
            if (SvgGeometry.TryLength(style, element.LocalName, property, view, out float? length) && length is { } value)
                Attribute(property.Name, Number(value));
        if (
            moves
            && MatrixOf(element, style, view) is { IsIdentity: false } m
            && float.IsFinite(m.GetDeterminant() + m.M31 + m.M32)
        )
            Attribute(
                "transform",
                $"matrix({Number(m.M11)} {Number(m.M12)} {Number(m.M21)} {Number(m.M22)} {Number(m.M31)} {Number(m.M32)})"
            );
        if (style.Get(Display) is CssKeyword { Name: "none" })
            Attribute(Display.Name, "none");
        // A part of what is hidden can be visible again.
        if (!IsVisible(style) || element.ParentElement is { } parent && !IsVisible(_styles.GetComputedStyle(parent)))
            Attribute(Visibility.Name, PaintText(style, Visibility));
    }

    private Matrix3x2 MatrixOf(HtmlElement element, ComputedStyle style, Vector2 view)
    {
        if (SvgGeometry.IsAboutOwnBox(style))
        {
            _drawing ??= new SvgDrawing(_root, _styles, _width, _height, SvgDrawing.MaxPoints);
            if (_drawing.TransformOf(element) is { } own)
                return own;
            if (element.LocalName == "use")
                Report("transform-box: fill-box has no box for an SVG use element.");
        }
        return SvgGeometry.Transform(style, SvgReader.Transform(element.GetAttributeValue("transform")), view, null);
    }

    private static bool IsVisible(ComputedStyle style) => style.Get(Visibility) is CssKeyword { Name: "visible" };

    // The host's rasterizer is given a paint server's address unquoted.
    private static string PaintText(ComputedStyle style, CssProperty property) =>
        style.Get(property) is CssUrl url ? $"url({url.Address})" : CssValueWriter.Write(property, style.Get(property), style);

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
