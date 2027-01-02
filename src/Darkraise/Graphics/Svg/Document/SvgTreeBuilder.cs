// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/svgtree/parse.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Graphics.Svg.Document;

/// <summary>Applies the style sheets to a document's elements and copies in what <c>use</c> names.</summary>
internal sealed class SvgTreeBuilder
{
    private const int MaxDepth = 512;

    // Properties the font shorthand sets back, in usvg's order.
    private static readonly (string Name, string Value)[] FontDefaults =
    [
        ("font-style", "normal"),
        ("font-variant", "normal"),
        ("font-weight", "normal"),
        ("font-stretch", "normal"),
        ("font-kerning", "auto"),
    ];

    private readonly SvgWork _work;
    private readonly SvgStyleSheet _styles;
    private readonly Dictionary<string, SvgXmlElement> _sources = [];
    private readonly Dictionary<string, SvgNode> _ids = [];
    private readonly HashSet<SvgXmlElement> _open = [];

    // What style attributes and font properties say, so that the copies of an element share the values.
    private readonly Dictionary<string, List<SvgDeclaration>> _declarations = [];
    private readonly Dictionary<string, List<(string Name, string Value)>?> _fonts = [];

    private SvgTreeBuilder(SvgXmlElement root, SvgWork work)
    {
        _work = work;
        _styles = SvgStyleSheet.Read(root, work);
        foreach (SvgXmlElement element in root.Descendants())
        {
            if (element.Get("id") is { } id)
                _sources.TryAdd(id, element);
        }
    }

    internal static SvgTree Build(ReadOnlyMemory<byte> document, SvgWork work)
    {
        SvgXmlElement source = SvgXmlElement.Read(document, work);
        if (source is not { Name: "svg", IsSvg: true })
            throw new MalformedFileException("The document's root is not an SVG svg element.");
        var builder = new SvgTreeBuilder(source, work);
        SvgNode root = builder.AddElement(source, null, "svg", isCopy: false);
        builder.AddChildren(source, source, root, isCopy: false, 0);
        return new SvgTree(root, builder._ids);
    }

    private void AddChildren(SvgXmlElement source, SvgXmlElement origin, SvgNode parent, bool isCopy, int depth)
    {
        foreach (SvgXmlElement child in source.Children)
            Add(child, origin, parent, isCopy, depth);
    }

    private void Add(SvgXmlElement source, SvgXmlElement origin, SvgNode parent, bool isCopy, int depth)
    {
        SvgWork.CheckStack();
        if (depth > MaxDepth)
            throw new LimitExceededException($"The SVG document nests elements more than {MaxDepth} deep.");
        if (NameOf(source) is not { } name || name == "style")
            return;
        SvgNode node = AddElement(source, parent, name == "a" ? "g" : name, isCopy);
        switch (name)
        {
            case "text":
                bool isPreserved = IsPreserved(node.Ancestors.FirstOrDefault(outer => outer.Has("space")), false);
                AddText(source, node, isPreserved, depth);
                SvgTextTrimmer.Trim(node, isPreserved);
                break;
            case "use":
                AddCopy(source, origin, node, depth + 1);
                break;
            default:
                AddChildren(source, origin, node, isCopy, depth + 1);
                break;
        }
    }

    private static string? NameOf(SvgXmlElement source) =>
        source.IsSvg && SvgNames.Elements.TryGetValue(source.Name, out string? name) ? name : null;

    private void AddCopy(SvgXmlElement use, SvgXmlElement origin, SvgNode node, int depth)
    {
        if (Source(use.Link) is not { } link || link == use || link == origin || NameOf(link) is null)
            return;
        foreach (SvgXmlElement inner in link.Descendants())
        {
            _work.Charge(8);
            if (inner == link || inner is not { Name: "use", IsSvg: true })
                continue;
            SvgXmlElement? second = Source(inner.Link);
            if (second is not null && (second == use || second == link))
                return;
        }

        // A longer circle of copies ends where it comes back to one that is being made.
        if (!_open.Add(link))
            return;
        Add(link, use, node, isCopy: true, depth + 1);
        _open.Remove(link);
    }

    private SvgXmlElement? Source(string? id) =>
        id is not null && _sources.TryGetValue(id, out SvgXmlElement? source) ? source : null;

    // The elements a text may hold, and its characters.
    private void AddText(SvgXmlElement source, SvgNode parent, bool isPreserved, int depth)
    {
        SvgWork.CheckStack();
        if (depth > MaxDepth)
            throw new LimitExceededException($"The SVG document nests elements more than {MaxDepth} deep.");
        foreach (SvgXmlElement child in source.Children)
        {
            if (child.IsText)
            {
                AddCharacters(child.Text, parent, isPreserved);
                continue;
            }

            string? name = NameOf(child);
            bool isReference = name == "tref";
            if (name is "a" or "tref")
                name = "tspan";
            if (name is not ("tspan" or "textPath") || (name == "textPath" && source.Name != "text"))
                continue;
            SvgNode node = AddElement(child, parent, name, isCopy: false);
            bool isChildPreserved = IsPreserved(node, isPreserved);
            if (!isReference)
            {
                AddText(child, node, isChildPreserved, depth + 1);
            }
            else if (Source(child.Link) is { } link && NameOf(link) is not null)
            {
                var words = new System.Text.StringBuilder();
                foreach (SvgXmlElement piece in link.Descendants())
                {
                    _work.AddText(piece.Text.Length);
                    words.Append(piece.Text);
                }

                if (words.Length > 0)
                    AddCharacters(words.ToString(), node, isChildPreserved);
            }
        }
    }

    private void AddCharacters(string text, SvgNode parent, bool isPreserved)
    {
        _work.AddElement();
        _work.AddText(text.Length);
        parent.Children.Add(new SvgNode(parent, "") { Text = SvgTextTrimmer.Clean(text, isPreserved) });
    }

    private static bool IsPreserved(SvgNode? node, bool otherwise) =>
        node?.Get("space") is { } space ? space == "preserve" : otherwise;

    private SvgNode AddElement(SvgXmlElement source, SvgNode? parent, string name, bool isCopy)
    {
        _work.AddElement();
        var node = new SvgNode(parent, name);
        _work.Charge(source.Attributes.Count);
        foreach (SvgXmlAttribute attribute in source.Attributes)
        {
            // These are properties of style sheets alone, and so are the values image-rendering has got since.
            bool isStyleOnly =
                attribute.Name is "mix-blend-mode" or "isolation" or "font-kerning"
                || (
                    attribute.Name == "image-rendering"
                    && attribute.Value is "smooth" or "high-quality" or "crisp-edges" or "pixelated"
                );
            bool isKnown =
                attribute.Namespace
                is ""
                    or Darkraise.Imaging.Svg.SvgDocument.Namespace
                    or SvgXmlElement.XLink
                    or SvgXmlElement.Xml;
            if (!isKnown || isStyleOnly || (isCopy && attribute.Name == "id"))
                continue;
            if (Resolve(node, attribute.Name, attribute.Value) is not { } value)
                continue;
            _work.AddAttribute();
            node.Add(attribute.Name, value);
        }

        foreach (SvgDeclaration declaration in _styles.For(source, _work))
            Apply(node, declaration);
        if (source.Get("style") is { } style)
        {
            _work.ChargeReading(style);
            if (!_declarations.TryGetValue(style, out List<SvgDeclaration>? declarations))
                _declarations[style] = declarations = SvgStyleSheet.ParseDeclarations(style);
            foreach (SvgDeclaration declaration in declarations)
                Apply(node, declaration);
        }

        _work.Charge(node.InheritedLength);
        parent?.Children.Add(node);
        if (node.Get("id") is { } id)
            _ids[id] = node;
        return node;
    }

    private void Apply(SvgNode node, SvgDeclaration declaration)
    {
        (string name, string value, bool isImportant) = declaration;
        if (name == "marker")
        {
            Set("marker-start", value);
            Set("marker-mid", value);
            Set("marker-end", value);
        }
        else if (name == "font")
        {
            if (!_fonts.TryGetValue(value, out List<(string Name, string Value)>? font))
                _fonts[value] = font = SvgFontShorthand.Parse(value);
            if (font is null)
                return;
            foreach ((string property, string initial) in FontDefaults)
                Set(property, initial);
            foreach ((string property, string part) in font)
                Set(property, part);
        }
        else if (SvgNames.IsStyle(name))
        {
            Set(name, value);
        }

        void Set(string property, string text)
        {
            if (Resolve(node, property, text) is { } resolved)
                node.Style(property, resolved, isImportant);
        }
    }

    // The value itself, or what "inherit" stands for; null for an attribute that is not kept.
    private static string? Resolve(SvgNode node, string name, string value)
    {
        if (name is "style" or "class" || (node.Name == "tspan" && name == "href"))
            return null;
        if (value != "inherit" || !SvgNames.TryGetInitial(name, out string initial))
            return value;
        string? inherited = SvgNames.IsInherited(name) ? node.Parent?.FindValue(name) : node.Parent?.Get(name);
        return inherited
            ?? initial switch
            {
                "" => null,
                _ => initial,
            };
    }
}
