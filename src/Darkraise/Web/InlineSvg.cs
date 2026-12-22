using System.Buffers;
using System.Globalization;
using System.Text;
using System.Xml;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Imaging.Svg;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>
/// D13: an inline <c>svg</c> element written as an SVG document for the host's rasterizer. Each SVG element's computed
/// <c>fill</c>, <c>stroke</c>, <c>stroke-width</c>, <c>opacity</c> and <c>color</c> are written as presentation
/// attributes (the root's opacity is its box's, which layout paints), and <c>display</c> and <c>visibility</c> where they hide
/// it, so the page's style sheets reach a rasterizer that reads no CSS; <c>style</c> and <c>class</c> attributes and
/// <c>style</c>, <c>script</c>, <c>foreignObject</c> and <c>text</c> elements are left out. The HTML parser lower-cases names; the HTML standard's tables give SVG's back.
/// </summary>
internal static class InlineSvg
{
    private const string XlinkNamespace = "http://www.w3.org/1999/xlink";

    private const int CharactersPerStep = 64;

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
    /// <param name="hasText">Whether a <c>text</c> element was left out.</param>
    internal static string Serialize(HtmlElement svg, StyleEngine styles, float width, float height, out bool hasText)
    {
        var builder = new StringBuilder();
        hasText = false;
        builder.Append("<svg xmlns=\"").Append(SvgDocument.Namespace).Append("\" xmlns:xlink=\"").Append(XlinkNamespace);
        builder.Append('"');
        Attribute(builder, "width", Number(width));
        Attribute(builder, "height", Number(height));
        WriteAttributes(builder, svg, styles, root: true);
        builder.Append('>');
        WriteChildren(builder, svg, styles, depth: 1, ref hasText);
        builder.Append("</svg>");
        return builder.ToString();
    }

    private static void WriteChildren(StringBuilder builder, HtmlElement parent, StyleEngine styles, int depth, ref bool hasText)
    {
        if (depth >= WebLimits.MaxTreeDepth)
            return;
        for (HtmlNode? node = parent.FirstChild; node is not null; node = node.NextSibling)
        {
            if (builder.Length > SvgDocument.MaxBytes)
                return;
            styles.Meter?.Step(1);
            if (node is HtmlTextNode text)
            {
                styles.Meter?.Step(text.Text.Length / CharactersPerStep);
                builder.Append(Escape(text.Text, attribute: false));
                continue;
            }
            if (node is not HtmlElement element)
                continue;
            if (Skipped.Contains(element.LocalName))
            {
                hasText |= element.LocalName == "text";
                continue;
            }
            if (!IsName(element.LocalName))
                continue;
            string name = ElementName(element.LocalName);
            builder.Append('<').Append(name);
            WriteAttributes(builder, element, styles, root: false);
            builder.Append('>');
            WriteChildren(builder, element, styles, depth + 1, ref hasText);
            builder.Append("</").Append(name).Append('>');
        }
    }

    private static void WriteAttributes(StringBuilder builder, HtmlElement element, StyleEngine styles, bool root)
    {
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            styles.Meter?.Step(1 + attribute.Value.Length / CharactersPerStep);
            string name = attribute.Name;
            if (
                name is "style" or "class" or "xmlns"
                || PaintNames.Contains(name)
                || (root && name is "width" or "height")
                || !Writable(name)
            )
                continue;
            Attribute(builder, AttributeName(name), attribute.Value);
        }
        ComputedStyle style = styles.GetComputedStyle(element);
        foreach (CssProperty property in Paint)
            if (!(root && property.Name == "opacity"))
                Attribute(builder, property.Name, PaintText(style, property));
        if (root)
            return;
        if (style.Get(Display) is CssKeyword { Name: "none" })
            Attribute(builder, Display.Name, "none");
        // A part of what is hidden can be visible again.
        if (!IsVisible(style) || element.ParentElement is { } parent && !IsVisible(styles.GetComputedStyle(parent)))
            Attribute(builder, Visibility.Name, PaintText(style, Visibility));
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

    private static void Attribute(StringBuilder builder, string name, string value) =>
        builder.Append(' ').Append(name).Append("=\"").Append(Escape(value, attribute: true)).Append('"');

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

    private static string Number(float value) => Math.Max(0, value).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>SVG's spelling of an element name the parser lowered.</summary>
    internal static string ElementName(string name) => ElementNames.GetValueOrDefault(name, name);

    /// <summary>SVG's spelling of an attribute name the parser lowered.</summary>
    internal static string AttributeName(string name) => AttributeNames.GetValueOrDefault(name, name);

    private static Dictionary<string, string> Table(string names) =>
        names.Split(' ').ToDictionary(name => name.ToLowerInvariant(), name => name, StringComparer.Ordinal);
}
