using System.Buffers;
using System.Globalization;
using System.Text;
using System.Xml;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Imaging.Svg;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>
/// D13: an inline <c>svg</c> element written as an SVG document for the host's rasterizer. Each SVG element's computed
/// <c>fill</c>, <c>stroke</c>, <c>stroke-width</c>, <c>opacity</c> and <c>color</c> are written as presentation
/// attributes (the root's opacity is its box's, which layout paints), so the page's style sheets reach a rasterizer that
/// reads no CSS, and so are the fonts of <c>text</c> elements; <c>style</c> and <c>class</c> attributes and <c>style</c>, <c>script</c>, <c>foreignObject</c>
/// elements are left out, and <c>text</c> elements for a rasterizer that draws none. The HTML parser lower-cases names; the HTML standard's tables give SVG's back.
/// </summary>
internal static class InlineSvg
{
    private const string XlinkNamespace = "http://www.w3.org/1999/xlink";

    private static readonly CssProperty[] Paint =
    [
        CssProperties.Find("fill")!,
        CssProperties.Find("stroke")!,
        CssProperties.Find("stroke-width")!,
        CssProperties.Find("opacity")!,
        CssProperties.Find("color")!,
    ];

    private static readonly CssProperty[] Fonts =
    [
        CssProperties.Find("font-family")!,
        CssProperties.Find("font-size")!,
        CssProperties.Find("font-weight")!,
        CssProperties.Find("font-style")!,
    ];

    private static readonly SearchValues<char> Escaped = SearchValues.Create("&<>\"\t\n\r");

    private static readonly HashSet<string> PaintNames = new(Paint.Select(property => property.Name), StringComparer.Ordinal);

    private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal) { "style", "script", "foreignobject" };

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

    /// <summary>Serializes <paramref name="svg"/>, its size set to the drawn content box.</summary>
    /// <param name="svg">The outer svg element.</param>
    /// <param name="styles">The page's style engine.</param>
    /// <param name="width">The content box's width in CSS pixels.</param>
    /// <param name="height">The content box's height in CSS pixels.</param>
    /// <param name="keepsText">Whether the rasterizer draws text.</param>
    /// <param name="hasText">Whether a <c>text</c> element was left out.</param>
    internal static string Serialize(
        HtmlElement svg,
        StyleEngine styles,
        float width,
        float height,
        bool keepsText,
        out bool hasText
    )
    {
        var builder = new StringBuilder();
        hasText = false;
        builder.Append("<svg xmlns=\"").Append(SvgDocument.Namespace).Append("\" xmlns:xlink=\"").Append(XlinkNamespace);
        builder.Append('"');
        Attribute(builder, "width", Number(width));
        Attribute(builder, "height", Number(height));
        WriteAttributes(builder, svg, styles, root: true);
        builder.Append('>');
        WriteChildren(builder, svg, styles, keepsText, ref hasText);
        builder.Append("</svg>");
        return builder.ToString();
    }

    private static void WriteChildren(
        StringBuilder builder,
        HtmlElement parent,
        StyleEngine styles,
        bool keepsText,
        ref bool hasText
    )
    {
        for (HtmlNode? node = parent.FirstChild; node is not null; node = node.NextSibling)
        {
            if (node is HtmlTextNode text)
            {
                builder.Append(Escape(text.Text, attribute: false));
                continue;
            }
            if (node is not HtmlElement element)
                continue;
            if (Skipped.Contains(element.LocalName))
                continue;
            if (!keepsText && element.LocalName == "text")
            {
                hasText = true;
                continue;
            }

            if (!IsName(element.LocalName))
                continue;
            string name = ElementNames.GetValueOrDefault(element.LocalName, element.LocalName);
            builder.Append('<').Append(name);
            WriteAttributes(builder, element, styles, root: false);
            builder.Append('>');
            WriteChildren(builder, element, styles, keepsText, ref hasText);
            builder.Append("</").Append(name).Append('>');
        }
    }

    private static void WriteAttributes(StringBuilder builder, HtmlElement element, StyleEngine styles, bool root)
    {
        bool isText = element.LocalName is "text" or "tspan" or "textpath";
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            string name = attribute.Name;
            if (
                name is "style" or "class" or "xmlns"
                || PaintNames.Contains(name)
                || (isText && Fonts.Any(property => property.Name == name))
                || (root && name is "width" or "height")
                || !Writable(name)
            )
                continue;
            Attribute(builder, AttributeNames.GetValueOrDefault(name, name), attribute.Value);
        }
        ComputedStyle style = styles.GetComputedStyle(element);
        foreach (CssProperty property in Paint)
            if (!(root && property.Name == "opacity"))
                Attribute(builder, property.Name, ComputedValueWriter.Write(style, property));
        foreach (CssProperty property in isText ? Fonts : [])
            Attribute(builder, property.Name, ComputedValueWriter.Write(style, property));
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

    private static Dictionary<string, string> Table(string names) =>
        names.Split(' ').ToDictionary(name => name.ToLowerInvariant(), name => name, StringComparer.Ordinal);
}
