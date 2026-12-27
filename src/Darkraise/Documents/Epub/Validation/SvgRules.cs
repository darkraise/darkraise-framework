using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The rules of SVG, alone and in XHTML.</summary>
internal sealed partial class SvgRules(
    ValidationContext context,
    string path,
    Vocabularies words,
    Action<LinkKind, XObject, string> collect
)
{
    private static readonly XNamespace H = HtmlGrammar.Html;
    private static readonly XNamespace S = HtmlGrammar.Svg;
    private static readonly XNamespace Ops = HtmlGrammar.Ops;
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    // Those that are drawn, or hold what is drawn, may say what they mean.
    private static readonly HashSet<string> s_meaningful = Vocabularies.Words(
        "a circle ellipse foreignObject g image line path polygon polyline rect svg switch symbol text textPath tspan use audio video canvas iframe"
    );
    private static readonly HashSet<string> s_elements = Vocabularies.Words(
        """
        a altGlyph altGlyphDef altGlyphItem animate animateColor animateMotion animateTransform audio canvas circle clipPath color-profile
        cursor defs desc discard ellipse feBlend feColorMatrix feComponentTransfer feComposite feConvolveMatrix feDiffuseLighting
        feDisplacementMap feDistantLight feDropShadow feFlood feFuncA feFuncB feFuncG feFuncR feGaussianBlur feImage feMerge feMergeNode
        feMorphology feOffset fePointLight feSpecularLighting feSpotLight feTile feTurbulence filter font font-face font-face-format
        font-face-name font-face-src font-face-uri foreignObject g glyph glyphRef hatch hatchpath hkern iframe image line linearGradient
        marker mask mesh meshgradient meshpatch meshrow metadata missing-glyph mpath path pattern polygon polyline radialGradient rect
        script set solidcolor stop style svg switch symbol text textPath title tref tspan unknown use video view vkern
        """
    );
    private static readonly string[] s_paints =
    [
        "fill",
        "stroke",
        "filter",
        "mask",
        "marker-start",
        "marker-mid",
        "marker-end",
        "clip-path",
    ];

    internal void Check(XElement root, bool isInline)
    {
        foreach (XElement element in root.DescendantsAndSelf())
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (element.Name.Namespace != S || IsInHtml(element, root))
                continue;
            string name = element.Name.LocalName;
            if (!s_elements.Contains(name))
                context.Usage("RSC-025", path, element, $"element \"{name}\" not allowed here");
            CheckAttributes(element, name, isRoot: element == root && !isInline);
            CheckLinks(element, name);
            if (name == "foreignObject")
                CheckForeign(element, isInline);
            else if (name == "title")
                CheckTitle(element);
        }
    }

    private static bool IsInHtml(XElement element, XElement root)
    {
        for (XElement? around = element; around is not null && around != root; around = around.Parent)
        {
            if (around.Name.Namespace == H)
                return true;
        }

        return false;
    }

    private void CheckAttributes(XElement element, string name, bool isRoot)
    {
        foreach (XAttribute attribute in element.Attributes().Where(one => one.Name.Namespace == Ops))
        {
            if (attribute.Name.LocalName == "type" && s_meaningful.Contains(name))
            {
                foreach (string word in Vocabularies.Split(attribute.Value))
                {
                    if (
                        words.TryResolve(context, path, attribute, word, out string prefix, out _)
                        && prefix.Length == 0
                        && !Vocabularies.IsStructure(word)
                    )
                        context.Usage("OPF-088", path, attribute, $"The word '{word}' of \"epub:type\" is not known.");
                }
            }
            else if (attribute.Name.LocalName != "prefix" || !isRoot)
            {
                context.Schema(path, attribute, $"attribute \"epub:{attribute.Name.LocalName}\" not allowed here");
            }
        }

        if (element.Attribute(XLink + "href") is not { } old)
            return;
        if (element.Attribute("href") is not { } current)
        {
            context.Usage("HTM-062", path, old, "The attribute \"xlink:href\" is outdated; \"href\" is enough.");
        }
        else if (current.Value != old.Value)
        {
            context.Usage("HTM-063", path, old, "The attributes \"href\" and \"xlink:href\" have different values.");
        }
    }

    private void CheckLinks(XElement element, string name)
    {
        foreach (
            string href in element
                .Attributes("href")
                .Concat(element.Attributes(XLink + "href"))
                .Select(one => one.Value)
                .Distinct()
        )
        {
            LinkKind? kind = name switch
            {
                "a" => LinkKind.Hyperlink,
                "image" or "feImage" => LinkKind.Image,
                "font-face-uri" => LinkKind.Font,
                "use" => LinkKind.SvgUse,
                "script" => LinkKind.Script,
                "linearGradient" or "radialGradient" or "pattern" or "textPath" or "tref" or "mpath" => LinkKind.Other,
                _ => null,
            };
            if (kind is { } known)
                collect(known, element, href);
            if (
                name == "a"
                && !element.Value.Any(letter => !char.IsWhiteSpace(letter))
                && element.Attribute(XLink + "title") is null
                && element.Attribute("aria-label") is null
                && !element.Elements(S + "title").Any()
            )
                context.Usage("ACC-011", path, element, "The link has no text for those who cannot see it.");
        }

        foreach (string paint in s_paints)
        {
            if ((string?)element.Attribute(paint) is { } value && UrlPattern().Match(value) is { Success: true } url)
                collect(paint == "clip-path" ? LinkKind.SvgClip : LinkKind.SvgPaint, element, url.Groups[1].Value);
        }
    }

    private void CheckForeign(XElement element, bool isInline)
    {
        if ((!isInline || context.IsEpub2) && element.Elements(H + "body").ToList() is { Count: > 0 } bodies)
        {
            foreach (XElement body in bodies.Skip(1))
                context.Schema(path, body, "element \"body\" not allowed here");
            foreach (XElement body in bodies)
                HtmlGrammar.Epub3.CheckContent(context, path, body, "body");
            return;
        }

        HtmlGrammar.Epub3.CheckContent(context, path, element, "section");
    }

    private void CheckTitle(XElement element)
    {
        foreach (XElement child in element.Elements())
        {
            if (child.Name.Namespace != H)
                context.Schema(path, child, $"elements from namespace \"{child.Name.NamespaceName}\" are not allowed");
            else if (child.Name.LocalName is "body")
                CheckWhole(child, element);
            else if (child.Name.LocalName is not ("html" or "head"))
                HtmlGrammar.Epub3.Check(context, path, child);
        }
    }

    private void CheckWhole(XElement body, XElement title)
    {
        if (title.Nodes().OfType<XText>().Any(text => text.Value.Trim().Length > 0))
            context.Schema(path, body, "element \"body\" not allowed here");
        foreach (XElement svg in body.Elements(S + "svg"))
            context.Schema(path, svg, $"elements from namespace \"{S.NamespaceName}\" are not allowed");
    }

    [GeneratedRegex("""url\((?>["'\s]*)((?>[^"'()]+))["']?\s*\)""")]
    private static partial Regex UrlPattern();
}
