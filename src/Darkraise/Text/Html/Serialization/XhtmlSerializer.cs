using System.Text;
using System.Xml;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Serialization;

/// <summary>
/// Writes a parsed HTML document as well-formed XHTML: elements in the XHTML namespace (SVG and MathML subtrees in
/// theirs), void elements self-closed, attributes double-quoted, text escaped, and every character HTML names with an
/// entity written as a numeric reference, since XML knows no HTML entity names. Characters XML 1.0 cannot hold are
/// dropped and counted, so the caller can decide whether the text survived.
/// </summary>
public static class XhtmlSerializer
{
    private const string XhtmlNamespace = "http://www.w3.org/1999/xhtml";
    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    private static readonly Dictionary<string, string> KnownPrefixes = new(StringComparer.Ordinal)
    {
        ["epub"] = "http://www.idpf.org/2007/ops",
        ["xlink"] = "http://www.w3.org/1999/xlink",
        ["svg"] = SvgNamespace,
        ["m"] = MathMlNamespace,
        ["mathml"] = MathMlNamespace,
    };

    // HTML names are case-insensitive and the tokenizer lowers them, but XML readers know SVG and MathML names only in
    // their own case. The tables are the HTML standard's, with the attributes only SVG 1.1 has.
    private static readonly Dictionary<string, string> SvgElementNames = ByLowerCase([
        "altGlyph",
        "altGlyphDef",
        "altGlyphItem",
        "animateColor",
        "animateMotion",
        "animateTransform",
        "clipPath",
        "feBlend",
        "feColorMatrix",
        "feComponentTransfer",
        "feComposite",
        "feConvolveMatrix",
        "feDiffuseLighting",
        "feDisplacementMap",
        "feDistantLight",
        "feDropShadow",
        "feFlood",
        "feFuncA",
        "feFuncB",
        "feFuncG",
        "feFuncR",
        "feGaussianBlur",
        "feImage",
        "feMerge",
        "feMergeNode",
        "feMorphology",
        "feOffset",
        "fePointLight",
        "feSpecularLighting",
        "feSpotLight",
        "feTile",
        "feTurbulence",
        "foreignObject",
        "glyphRef",
        "linearGradient",
        "radialGradient",
        "textPath",
    ]);

    private static readonly Dictionary<string, string> SvgAttributeNames = ByLowerCase([
        "attributeName",
        "attributeType",
        "baseFrequency",
        "baseProfile",
        "calcMode",
        "clipPathUnits",
        "contentScriptType",
        "contentStyleType",
        "diffuseConstant",
        "edgeMode",
        "externalResourcesRequired",
        "filterRes",
        "filterUnits",
        "glyphRef",
        "gradientTransform",
        "gradientUnits",
        "kernelMatrix",
        "kernelUnitLength",
        "keyPoints",
        "keySplines",
        "keyTimes",
        "lengthAdjust",
        "limitingConeAngle",
        "markerHeight",
        "markerUnits",
        "markerWidth",
        "maskContentUnits",
        "maskUnits",
        "numOctaves",
        "pathLength",
        "patternContentUnits",
        "patternTransform",
        "patternUnits",
        "pointsAtX",
        "pointsAtY",
        "pointsAtZ",
        "preserveAlpha",
        "preserveAspectRatio",
        "primitiveUnits",
        "refX",
        "refY",
        "repeatCount",
        "repeatDur",
        "requiredExtensions",
        "requiredFeatures",
        "specularConstant",
        "specularExponent",
        "spreadMethod",
        "startOffset",
        "stdDeviation",
        "stitchTiles",
        "surfaceScale",
        "systemLanguage",
        "tableValues",
        "targetX",
        "targetY",
        "textLength",
        "viewBox",
        "viewTarget",
        "xChannelSelector",
        "yChannelSelector",
        "zoomAndPan",
    ]);

    private static readonly HashSet<int> EntityNamedCharacters = BuildEntityNamedCharacters();

    // The tree builder does not bound nesting, and a stack overflow cannot be caught.
    private const int MaxDepth = 1024;

    // Only these identifier pairs are copied; any other DOCTYPE becomes <!DOCTYPE html>, so source text never
    // reaches the output's document type declaration.
    private static readonly Dictionary<string, string> KnownDoctypes = new(StringComparer.Ordinal)
    {
        ["-//W3C//DTD XHTML 1.1//EN"] = "http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd",
        ["-//W3C//DTD XHTML 1.0 Strict//EN"] = "http://www.w3.org/TR/xhtml1/DTD/xhtml1-strict.dtd",
        ["-//W3C//DTD XHTML 1.0 Transitional//EN"] = "http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd",
        ["-//W3C//DTD XHTML 1.0 Frameset//EN"] = "http://www.w3.org/TR/xhtml1/DTD/xhtml1-frameset.dtd",
    };

    /// <summary>Serialises <paramref name="document"/>, leaving out the characters XML 1.0 cannot hold.</summary>
    public static string Serialize(HtmlDocument document) => Serialize(document, out _);

    /// <summary>Serialises <paramref name="document"/>, reporting how many characters XML 1.0 could not hold.</summary>
    public static string Serialize(HtmlDocument document, out int droppedCharacters)
    {
        ArgumentNullException.ThrowIfNull(document);
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            OmitXmlDeclaration = false,
            Indent = false,
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
            CheckCharacters = true,
        };

        using var output = new Utf8StringWriter();
        var state = new WriteState();
        using (var writer = XmlWriter.Create(output, settings))
        {
            writer.WriteStartDocument();
            foreach (var child in document.ChildNodes)
                WriteNode(writer, child, XhtmlNamespace, state);
            writer.WriteEndDocument();
        }

        droppedCharacters = state.DroppedCharacters;
        return output.ToString();
    }

    private sealed class WriteState
    {
        public int DroppedCharacters { get; set; }

        public bool RootWritten { get; set; }

        public int Depth { get; set; }

        /// <summary>Every element walked, written or unwrapped, so the bound also covers unwrapped nesting.</summary>
        public int Nesting { get; set; }
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public Utf8StringWriter()
            : base(System.Globalization.CultureInfo.InvariantCulture) { }

        public override Encoding Encoding => Encoding.UTF8;
    }

    private static void WriteNode(XmlWriter writer, HtmlNode node, string namespaceUri, WriteState state)
    {
        switch (node)
        {
            case HtmlElement element:
                WriteElement(writer, element, namespaceUri, state);
                break;
            case HtmlTextNode text:
                // Text outside the root element (whitespace around <html>) has no place in an XML document.
                if (state.Depth > 0)
                    WriteText(writer, text.Text, state);
                break;
            case HtmlComment comment:
                WriteComment(writer, comment.NodeValue ?? string.Empty);
                break;
            case HtmlDocumentType doctype when !state.RootWritten:
                var known =
                    KnownDoctypes.TryGetValue(doctype.PublicId ?? string.Empty, out var systemId)
                    && string.Equals(systemId, doctype.SystemId, StringComparison.Ordinal);
                // XmlWriter writes a bare DOCTYPE as "<!DOCTYPE html >"; the raw form is the one EPUB uses.
                if (known)
                    writer.WriteDocType("html", doctype.PublicId, systemId, null);
                else
                    writer.WriteRaw("<!DOCTYPE html>");
                break;
        }
    }

    private static void WriteElement(XmlWriter writer, HtmlElement element, string inheritedNamespace, WriteState state)
    {
        // XML allows one root element; the HTML tree builder never produces a second.
        if (state.RootWritten && state.Depth == 0)
            return;

        var (prefix, localName) = SplitName(element.LocalName);
        var namespaceUri = prefix is null
            ? localName switch
            {
                "svg" => SvgNamespace,
                "math" => MathMlNamespace,
                _ => inheritedNamespace,
            }
            : ResolvePrefix(element, prefix);
        if (namespaceUri == SvgNamespace)
            localName = SvgElementNames.GetValueOrDefault(localName, localName);

        if (++state.Nesting > MaxDepth)
            throw new InvalidOperationException($"XHTML serialization exceeded the maximum nesting depth of {MaxDepth}.");
        try
        {
            WriteElementBody(writer, element, prefix, localName, namespaceUri, inheritedNamespace, state);
        }
        finally
        {
            state.Nesting--;
        }
    }

    private static void WriteElementBody(
        XmlWriter writer,
        HtmlElement element,
        string? prefix,
        string localName,
        string? namespaceUri,
        string inheritedNamespace,
        WriteState state
    )
    {
        // A name XML cannot hold is left out and its content kept.
        if (!IsNcName(localName) || namespaceUri is null)
        {
            foreach (var child in element.ChildNodes)
                WriteNode(writer, child, inheritedNamespace, state);
            return;
        }

        var declaresDefault = prefix is null && (!state.RootWritten || namespaceUri != inheritedNamespace);
        state.RootWritten = true;
        writer.WriteStartElement(prefix, localName, namespaceUri);

        // Written explicitly so the declaration comes first, where readers and diffs expect it.
        if (declaresDefault)
            writer.WriteAttributeString("xmlns", namespaceUri);

        // Declarations first, so a prefixed attribute before its declaration does not declare the prefix twice.
        foreach (
            var attribute in element.Attributes.OrderBy(attribute =>
                attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal) ? 0 : 1
            )
        )
            WriteAttribute(writer, element, attribute, namespaceUri, state);

        if (element.IsVoidElement && prefix is null && namespaceUri == XhtmlNamespace)
        {
            writer.WriteEndElement();
            return;
        }

        // A prefix says nothing about the default namespace, which is what unprefixed children are in.
        var childNamespace = prefix is null ? namespaceUri : inheritedNamespace;
        if (namespaceUri == SvgNamespace && localName is ("foreignObject" or "desc" or "title"))
            childNamespace = XhtmlNamespace;

        state.Depth++;
        foreach (var child in element.ChildNodes)
            WriteNode(writer, child, childNamespace, state);
        state.Depth--;

        // An empty <p/> or <div/> breaks readers that parse the file as HTML.
        writer.WriteFullEndElement();
    }

    private static void WriteAttribute(
        XmlWriter writer,
        HtmlElement owner,
        HtmlAttribute attribute,
        string ownerNamespace,
        WriteState state
    )
    {
        var (prefix, localName) = SplitName(attribute.Name);
        if (!IsNcName(localName))
            return;

        if (prefix is null)
        {
            // The element's own namespace already writes the default declaration.
            if (localName == "xmlns")
                return;
            writer.WriteStartAttribute(
                ownerNamespace switch
                {
                    SvgNamespace => SvgAttributeNames.GetValueOrDefault(localName, localName),
                    MathMlNamespace when localName == "definitionurl" => "definitionURL",
                    _ => localName,
                }
            );
        }
        else if (prefix == "xmlns")
        {
            if (localName == "xml" || localName == "xmlns" || string.IsNullOrEmpty(attribute.Value))
                return;
            writer.WriteStartAttribute("xmlns", localName, XmlnsNamespace);
        }
        else if (prefix == "xml")
        {
            writer.WriteStartAttribute("xml", localName, "http://www.w3.org/XML/1998/namespace");
        }
        else
        {
            var namespaceUri = ResolvePrefix(owner, prefix);
            if (namespaceUri is null)
                return;
            writer.WriteStartAttribute(prefix, localName, namespaceUri);
        }

        WriteText(writer, attribute.Value, state);
        writer.WriteEndAttribute();
    }

    private static void WriteText(XmlWriter writer, string text, WriteState state)
    {
        var run = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (char.IsHighSurrogate(character) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                var low = text[index + 1];
                index++;
                if (EntityNamedCharacters.Contains(char.ConvertToUtf32(character, low)))
                {
                    Flush(writer, run);
                    WriteDecimalReference(writer, char.ConvertToUtf32(character, low));
                }
                else
                {
                    run.Append(character).Append(low);
                }

                continue;
            }

            if (!XmlConvert.IsXmlChar(character))
            {
                state.DroppedCharacters++;
                continue;
            }

            if (character > 0x7F && EntityNamedCharacters.Contains(character))
            {
                Flush(writer, run);
                WriteDecimalReference(writer, character);
                continue;
            }

            run.Append(character);
        }

        Flush(writer, run);
    }

    // XmlWriter.WriteCharEntity writes hexadecimal references; decimal is what EPUB tooling and authors expect.
    private static void WriteDecimalReference(XmlWriter writer, int codePoint) =>
        writer.WriteRaw("&#" + codePoint.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";");

    private static void Flush(XmlWriter writer, StringBuilder run)
    {
        if (run.Length == 0)
            return;
        writer.WriteString(run.ToString());
        run.Clear();
    }

    /// <summary>XML forbids "--" inside a comment and a trailing "-".</summary>
    private static void WriteComment(XmlWriter writer, string text)
    {
        var safe = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (!XmlConvert.IsXmlChar(character))
                continue;
            if (character == '-' && safe.Length > 0 && safe[^1] == '-')
                safe.Append(' ');
            safe.Append(character);
        }

        if (safe.Length > 0 && safe[^1] == '-')
            safe.Append(' ');
        writer.WriteComment(safe.ToString());
    }

    private static (string? Prefix, string LocalName) SplitName(string name)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        return colon <= 0 || colon == name.Length - 1 ? (null, name) : (name[..colon], name[(colon + 1)..]);
    }

    /// <summary>The nearest declaration in the source wins; a known EPUB prefix serves when none is declared.</summary>
    private static string? ResolvePrefix(HtmlElement element, string prefix)
    {
        if (prefix == "xml")
            return "http://www.w3.org/XML/1998/namespace";
        if (!IsNcName(prefix) || prefix == "xmlns")
            return null;

        for (HtmlNode? node = element; node is HtmlElement current; node = current.ParentNode)
        {
            var declared = current.GetAttributeValue("xmlns:" + prefix);
            if (!string.IsNullOrEmpty(declared))
                return declared;
        }

        return KnownPrefixes.GetValueOrDefault(prefix);
    }

    private static bool IsNcName(string name)
    {
        if (string.IsNullOrEmpty(name) || !XmlConvert.IsStartNCNameChar(name[0]))
            return false;
        for (var index = 1; index < name.Length; index++)
        {
            if (!XmlConvert.IsNCNameChar(name[index]))
                return false;
        }

        return true;
    }

    private static Dictionary<string, string> ByLowerCase(string[] names) =>
        names.ToDictionary(name => name.ToLowerInvariant(), StringComparer.Ordinal);

    private static HashSet<int> BuildEntityNamedCharacters()
    {
        var characters = new HashSet<int>();
        foreach (var value in HtmlConstants.NamedEntities.Values)
        {
            if (value.Length == 1 && value[0] > 0x7F && !char.IsSurrogate(value[0]))
                characters.Add(value[0]);
            else if (value.Length == 2 && char.IsSurrogatePair(value[0], value[1]))
                characters.Add(char.ConvertToUtf32(value[0], value[1]));
        }

        return characters;
    }
}
