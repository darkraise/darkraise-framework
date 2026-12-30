using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The rules of XHTML documents.</summary>
internal sealed partial class ContentRules
{
    private static readonly XNamespace H = HtmlGrammar.Html;
    private static readonly XNamespace S = HtmlGrammar.Svg;
    private static readonly XNamespace M = HtmlGrammar.MathMl;
    private static readonly XNamespace Ops = HtmlGrammar.Ops;
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    private static readonly HashSet<string> s_formParts = ["button", "fieldset", "form", "input", "select", "textarea"];
    private static readonly HashSet<string> s_headings = ["h1", "h2", "h3", "h4", "h5", "h6"];
    private static readonly HashSet<string> s_obsolete = ["base", "embed", "rp"];
    private static readonly HashSet<string> s_unnamed =
    [
        "bdi",
        "head",
        "html",
        "link",
        "meta",
        "noscript",
        "script",
        "source",
        "style",
        "template",
        "title",
        "track",
        "base",
        "param",
    ];
    private static readonly Dictionary<string, string> s_misused = new(StringComparer.Ordinal)
    {
        ["aside"] = "aside",
        ["figure"] = "figure",
        ["li"] = "list-item",
        ["ol"] = "list",
        ["ul"] = "list",
        ["table"] = "table",
        ["tr"] = "table-row",
        ["td"] = "table-cell",
        ["th"] = "table-cell",
    };

    // Which elements may not be in one of the same kind, or in one of another, at any depth.
    private static readonly (string Inner, string[] Outer)[] s_nesting =
    [
        ("a", ["a"]),
        ("form", ["form"]),
        ("progress", ["progress"]),
        ("meter", ["meter"]),
        ("dfn", ["dfn"]),
        ("time", ["time"]),
        ("label", ["label"]),
        ("table", ["caption"]),
        ("header", ["header", "footer"]),
        ("footer", ["header", "footer"]),
        ("address", ["address"]),
        ("noscript", ["noscript"]),
        ("button", ["button", "a"]),
        ("input", ["button"]),
        ("select", ["button"]),
        ("textarea", ["button"]),
        ("iframe", ["button"]),
    ];
    private static readonly string[] s_ariaReferences =
    [
        "aria-describedby",
        "aria-flowto",
        "aria-labelledby",
        "aria-owns",
        "aria-controls",
        "aria-activedescendant",
        "aria-details",
        "aria-errormessage",
    ];

    private readonly ValidationContext _context;
    private readonly Publication _book;
    private readonly string _path;
    private readonly ManifestItem? _item;
    private ILookup<string, XElement>? _maps;
    private Dictionary<string, XElement> _ids = [];
    private Vocabularies _words = null!;
    private string? _base;

    internal ContentRules(ValidationContext context, Publication book, string path, ManifestItem? item) =>
        (_context, _book, _path, _item) = (context, book, path, item);

    internal void CheckXhtml(XmlFile file)
    {
        XElement root = file.Root;
        CheckDoctype(file);
        if (root.Name != H + "html")
        {
            _context.Schema(
                _path,
                root,
                root.Name.LocalName == "html"
                    ? $"elements from namespace \"{root.Name.NamespaceName}\" are not allowed"
                    : $"element \"{root.Name.LocalName}\" not allowed anywhere; expected element \"html\""
            );
            return;
        }

        _ids = Identifiers.Check(_context, _path, root);
        StoreIdentifiers(root);
        (_context.IsEpub2 ? HtmlGrammar.Epub2 : HtmlGrammar.Epub3).Check(_context, _path, root);
        _base = (string?)root.Elements(H + "head").Elements(H + "base").FirstOrDefault()?.Attribute("href");
        _words = Vocabularies.Read(_context, _path, _context.IsEpub2 ? null : root.Attribute(Ops + "prefix"), isPackage: false);
        CheckLanguages(root);
        CheckElements(root);
        CheckNesting(root);
        if (!_context.IsEpub2)
        {
            CheckHead(root);
            CheckReferencesOfIds(root);
            CheckViewport(root);
        }

        foreach (XElement svg in root.Descendants(S + "svg").Where(one => one.Parent!.Name.Namespace != S))
            new SvgRules(_context, _path, _words, Collect).Check(svg, isInline: true);
        foreach (XElement math in root.Descendants(M + "math"))
            CheckMath(math);
        CheckLinks(root);
        CheckStyles(root);
        CheckFeatures(root);
    }

    internal void CheckSvg(XmlFile file)
    {
        XElement root = file.Root;
        if (root.Name != S + "svg")
        {
            _context.Schema(_path, root, $"element \"{root.Name.LocalName}\" not allowed anywhere; expected element \"svg\"");
            return;
        }

        _ids = Identifiers.Check(_context, _path, root);
        StoreIdentifiers(root);
        foreach (XAttribute id in root.DescendantsAndSelf().Attributes("id"))
        {
            if (!PackageGrammar.IsName(id.Value.Trim()))
                _context.Schema(_path, id, $"value of attribute \"id\" is invalid: \"{id.Value}\"");
        }

        _words = Vocabularies.Read(_context, _path, root.Attribute(Ops + "prefix"), isPackage: false);
        CheckLanguages(root);
        new SvgRules(_context, _path, _words, Collect).Check(root, isInline: false);
        foreach (XProcessingInstruction sheet in file.Document.Nodes().OfType<XProcessingInstruction>())
        {
            if (sheet.Target == "xml-stylesheet" && HrefPattern().Match(sheet.Data) is { Success: true } href)
                Collect(LinkKind.StyleSheet, sheet, href.Groups[1].Value);
        }

        CheckLinks(root);
        CheckStyles(root);
        CheckFeatures(root);
        if (_item is { IsFixedLayout: true } && root.Attribute("viewBox") is null)
            _context.Error("HTM-048", _path, root, "A picture of a book of fixed layout needs a \"viewBox\" attribute.");
    }

    private void StoreIdentifiers(XElement root)
    {
        if (_item is null)
            return;
        int order = 0;
        _item.Ids = new(StringComparer.Ordinal);
        foreach (XElement element in root.DescendantsAndSelf())
        {
            order++;
            if ((string?)element.Attribute("id") is { } id)
                _item.Ids.TryAdd(id.Trim(), (order, element.Name.LocalName));
            else if (element.Name == H + "a" && (string?)element.Attribute("name") is { } name)
                _item.Ids.TryAdd(name.Trim(), (order, "a"));
        }
    }

    private void CheckDoctype(XmlFile file)
    {
        if (!file.HasDoctype)
            return;
        bool isRight = _context.IsEpub2
            ? file.PublicId
                is "-//W3C//DTD XHTML 1.1//EN"
                    or "-//W3C//DTD XHTML 1.0 Strict//EN"
                    or "-//W3C//DTD XHTML 1.0 Transitional//EN"
                && file.SystemId?.StartsWith("http://www.w3.org/TR/", StringComparison.Ordinal) != false
            : file.PublicId is null && file.SystemId is null or "about:legacy-compat";
        if (!isRight)
            _context.Error(
                "HTM-004",
                _path,
                null,
                $"The document type '{file.PublicId ?? file.SystemId ?? "html"}' does not go with this version of EPUB."
            );
    }

    private void CheckLanguages(XElement root)
    {
        foreach (XElement element in root.DescendantsAndSelf())
        {
            string? xml = (string?)element.Attribute(XNamespace.Xml + "lang"),
                html = element.Name.Namespace == H ? (string?)element.Attribute("lang") : null;
            if (xml is not null)
                Languages.Check(_context, _path, element, xml, mayBeEmpty: true);
            else if (html is not null)
                Languages.Check(_context, _path, element, html, mayBeEmpty: true);
            if (xml is not null && html is not null && !xml.Equals(html, StringComparison.OrdinalIgnoreCase))
                _context.Schema(_path, element, "lang and xml:lang attributes must have the same value.");
        }
    }

    private void CheckHead(XElement root)
    {
        XElement? head = root.Element(H + "head");
        if (head is null)
            return;
        XElement? title = head.Element(H + "title");
        if (title is null)
            _context.Warn("RSC-017", _path, head, "The \"head\" element should have a \"title\" child element.");
        else if (title.Value.Trim().Length == 0)
            _context.Schema(_path, title, "Element \"title\" must not be empty.");
        List<XElement> metas = [.. head.Elements(H + "meta")];
        List<XElement> types =
        [
            .. metas.Where(meta =>
                string.Equals((string?)meta.Attribute("http-equiv"), "content-type", StringComparison.OrdinalIgnoreCase)
            ),
        ];
        foreach (XElement type in types)
        {
            if (!ContentTypePattern().IsMatch(((string?)type.Attribute("content") ?? "").Trim()))
                _context.Schema(_path, type, "The \"content\" attribute must have the value \"text/html; charset=utf-8\"");
        }

        if (metas.Where(meta => meta.Attribute("charset") is not null).ElementAtOrDefault(1) is { } second)
            _context.Schema(_path, second, "There must not be more than one meta element with a charset attribute per document.");
        if (types.Count > 0 && metas.Any(meta => meta.Attribute("charset") is not null))
            _context.Schema(
                _path,
                types[0],
                "A document must not contain both a meta element in encoding declaration state (http-equiv='content-type') and a meta element with the charset attribute present."
            );
    }

    private void CheckElements(XElement root)
    {
        foreach (XElement element in root.DescendantsAndSelf())
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            if (element.Name.Namespace != H)
                continue;
            string name = element.Name.LocalName;
            if (_context.IsEpub2)
                continue;
            CheckAttributes(element, name);
            CheckTypes(element, name);
            if (s_obsolete.Contains(name))
                _context.Usage("HTM-055", _path, element, $"The element \"{name}\" is discouraged.");
            CheckElement(element, name);
        }

        foreach (XElement old in root.Descendants(Ops + "switch"))
            _context.Warn("RSC-017", _path, old, "The \"epub:switch\" element is deprecated.");
        foreach (XElement old in root.Descendants(Ops + "trigger"))
        {
            _context.Warn("RSC-017", _path, old, "The \"epub:trigger\" element is deprecated.");
            if ((string?)old.Attribute("ref") is { } target && !_ids.ContainsKey(target))
                _context.Schema(
                    _path,
                    old,
                    "The ref attribute must refer to an element in the same document (the target ID is missing)."
                );
            if (
                (string?)old.Attribute((XNamespace)HtmlGrammar.Events + "observer") is { } observer
                && !_ids.ContainsKey(observer)
            )
                _context.Schema(
                    _path,
                    old,
                    "The ev:observer attribute must refer to an element in the same document (the target ID is missing)."
                );
        }
    }

    private void CheckAttributes(XElement element, string name)
    {
        foreach (XAttribute attribute in element.Attributes())
        {
            string space = attribute.Name.NamespaceName,
                local = attribute.Name.LocalName;
            if (attribute.IsNamespaceDeclaration)
            {
                if (attribute.Name.LocalName == "epub" && attribute.Value != HtmlGrammar.Ops)
                    _context.Usage(
                        "HTM-010",
                        _path,
                        element,
                        $"Namespace \"{attribute.Value}\" is unusual for the prefix \"epub\"."
                    );
                continue;
            }

            if (space.Length == 0)
            {
                if (local.StartsWith("data-", StringComparison.Ordinal) && !DataPattern().IsMatch(local))
                    _context.Error("HTM-061", _path, attribute, $"'{local}' is not a valid name of a data attribute.");
                else if (local == "aria-describedat")
                    _context.Schema(_path, attribute, "attribute \"aria-describedat\" not allowed here");
                string? old = (name, local) switch
                {
                    ("img", "border") => "border",
                    ("script", "charset") => "charset",
                    ("style", "type") when MediaTypes.Clean(attribute.Value) == MediaTypes.Css => "type",
                    ("a", "name") => "name",
                    _ => null,
                };
                if (old is not null)
                    _context.Usage("RSC-036", _path, attribute, $"The use of the '{old}' attribute on \"{name}\" is obsolete.");
            }
            else if (space == HtmlGrammar.Ssml && local == "ph" && attribute.Value.Trim().Length == 0)
            {
                _context.Warn("HTM-007", _path, attribute, "The attribute \"ssml:ph\" is empty.");
            }
            else if (
                Uri.TryCreate(space, UriKind.Absolute, out Uri? url)
                && (
                    url.Host.EndsWith("w3.org", StringComparison.Ordinal)
                    || url.Host.EndsWith("idpf.org", StringComparison.Ordinal)
                )
                && space
                    is not (
                        HtmlGrammar.Xml
                        or HtmlGrammar.Ops
                        or HtmlGrammar.Ssml
                        or HtmlGrammar.Events
                        or "http://www.w3.org/1999/xlink"
                        or "http://www.w3.org/2005/11/its"
                    )
                && url.Host != "example.org"
            )
            {
                _context.Error(
                    "HTM-054",
                    _path,
                    attribute,
                    $"The attribute \"{local}\" is of a namespace that is reserved: '{space}'."
                );
            }
        }
    }

    private void CheckTypes(XElement element, string name)
    {
        if (element.Attribute(Ops + "type") is not { } types)
            return;
        if (s_unnamed.Contains(name))
        {
            _context.Schema(_path, types, "attribute \"epub:type\" not allowed here");
            return;
        }

        foreach (string word in Vocabularies.Split(types.Value))
        {
            if (!_words.TryResolve(_context, _path, types, word, out string prefix, out _) || prefix.Length > 0)
                continue;
            if (!Vocabularies.IsStructure(word))
                _context.Usage("OPF-088", _path, types, $"The word '{word}' of \"epub:type\" is not known.");
            else if (Vocabularies.DeprecatedStructure.Contains(word))
                _context.Usage("OPF-086b", _path, types, $"The word '{word}' of \"epub:type\" is deprecated.");
            if (s_misused.GetValueOrDefault(name) == word)
                _context.Usage(
                    "OPF-087",
                    _path,
                    types,
                    $"The word '{word}' of \"epub:type\" says what the element \"{name}\" says already."
                );
        }
    }

    private void CheckElement(XElement element, string name)
    {
        switch (name)
        {
            case "img":
                if (
                    element.Attribute("alt") is null
                    && element.Attribute("title") is null
                    && element.Attribute("aria-label") is null
                    && element.Attribute("aria-labelledby") is null
                    && !element.Ancestors(H + "figure").Any(figure => figure.Element(H + "figcaption") is not null)
                )
                    _context.Usage("ACC-001", _path, element, "The picture has no \"alt\" text for those who cannot see it.");
                break;
            case "a" or "area":
                if (element.Attribute("itemprop") is not null && element.Attribute("href") is null)
                {
                    _context.Schema(_path, element, $"element \"{name}\" missing required attribute \"href\"");
                    _context.Schema(
                        _path,
                        element,
                        $"If the itemprop is specified on an {name} element, then the href attribute must also be specified."
                    );
                }

                if (name == "area" && !element.Ancestors(H + "map").Any() && !element.Ancestors(H + "template").Any())
                    _context.Schema(_path, element, "The \"area\" element must have a \"map\" ancestor.");
                break;
            case "iframe" or "embed" or "object" or "audio" or "video" when element.Attribute("itemprop") is not null:
                string source = name == "object" ? "data" : "src";
                if (element.Attribute(source) is null)
                    _context.Schema(
                        _path,
                        element,
                        $"If the itemprop is specified on an {name} element, then the {source} attribute must also be specified."
                    );
                break;
            case "object" when element.Attribute("data") is null:
                _context.Schema(_path, element, "element \"object\" missing required attribute \"data\"");
                break;
            case "link":
                if (
                    element.Attribute("href") is null
                    && element.Attribute("imagesrcset") is null
                    && element.Attribute("property") is null
                    && element.Attribute("resource") is null
                )
                    _context.Schema(_path, element, "element \"link\" missing required attribute \"href\"");
                if (
                    element.Attribute("rel") is null
                    && element.Attribute("itemprop") is null
                    && element.Attribute("property") is null
                    && element.Attribute("resource") is null
                )
                    _context.Schema(_path, element, "element \"link\" missing required attribute \"rel\"");
                if (
                    element.Attribute("sizes") is not null
                    && !Vocabularies
                        .Split(((string?)element.Attribute("rel"))?.ToLowerInvariant())
                        .Any(one => one is "icon" or "apple-touch-icon")
                )
                    _context.Schema(_path, element, "The \"sizes\" attribute is only for a \"link\" of an icon.");
                break;
            case "script":
                bool isData =
                    element.Attribute("type") is { } type
                    && !MediaTypes.IsScript(MediaTypes.Clean(type.Value))
                    && type.Value.Length > 0;
                if (isData && element.Attribute("src") is not null)
                    _context.Schema(_path, element, "attribute \"src\" not allowed here; the element holds data and no script");
                break;
            case "map":
                string mapName = (string?)element.Attribute("name") ?? "";
                _maps ??= element
                    .Document!.Descendants(H + "map")
                    .ToLookup(map => (string?)map.Attribute("name") ?? "", StringComparer.Ordinal);
                if (mapName.Length > 0 && _maps[mapName].Skip(1).Any())
                    _context.Schema(_path, element, $"Duplicate map name \"{mapName}\"");
                break;
            case "select" when element.Attribute("multiple") is null:
                if (element.Descendants(H + "option").Count(option => option.Attribute("selected") is not null) > 1)
                    _context.Schema(
                        _path,
                        element,
                        "A \"select\" element whose \"multiple\" attribute is not specified must not have more than one selected \"option\"."
                    );
                break;
            case "audio" or "video":
                if (element.Elements(H + "track").Count(track => track.Attribute("default") is not null) > 1)
                    _context.Schema(
                        _path,
                        element,
                        "There must be no more than one \"track\" child element with the \"default\" attribute."
                    );
                if (element.Attribute("src") is not null && element.Elements(H + "source").FirstOrDefault() is { } extra)
                    _context.Schema(_path, extra, "element \"source\" not allowed here; the parent has a \"src\" attribute");
                break;
            case "source" when element.Parent?.Name != H + "picture" && element.Attribute("src") is null:
                _context.Schema(_path, element, "element \"source\" missing required attribute \"src\"");
                break;
            case "source" when element.Parent?.Name == H + "picture" && element.Attribute("srcset") is null:
                _context.Schema(_path, element, "element \"source\" missing required attribute \"srcset\"");
                break;
        }

        if ((string?)element.Attribute("role") is "doc-pageheader" or "doc-pagefooter")
        {
            if (element.Attribute("aria-label") is not null || element.Attribute("aria-labelledby") is not null)
                _context.Schema(_path, element, "The 'aria-label' attribute must not be specified on elements with this role.");
            if (name is not ("div" or "p" or "span"))
                _context.Schema(_path, element, $"value of attribute \"role\" is invalid on the element \"{name}\"");
        }

        foreach (string role in Vocabularies.Split((string?)element.Attribute("role")))
        {
            if (role is "doc-endnote" or "doc-biblioentry")
                _context.Warn("RSC-017", _path, element, $"The \"{role}\" role is deprecated.");
        }

        if (element.Attribute(XNamespace.Get(HtmlGrammar.Ssml) + "ph") is { } spoken)
        {
            if (element.Ancestors().Any(one => one.Attribute(spoken.Name) is not null))
                _context.Schema(
                    _path,
                    spoken,
                    "The ssml:ph attribute must not be specified on a descendant of an element that also carries this attribute."
                );
        }
    }

    private void CheckNesting(XElement root)
    {
        foreach ((string inner, string[] outer) in s_nesting)
        {
            if (_context.IsEpub2 && inner != "a")
                continue;
            foreach (XElement element in root.Descendants(H + inner))
            {
                for (XElement? around = element.Parent; around is not null; around = around.Parent)
                {
                    // A section of its own begins the headers and footers anew.
                    if (
                        inner is "header" or "footer"
                        && around.Name.LocalName is "article" or "aside" or "nav" or "section" or "main"
                    )
                        break;
                    if (around.Name.Namespace != H || !outer.Contains(around.Name.LocalName))
                        continue;
                    _context.Schema(
                        _path,
                        element,
                        $"The \"{around.Name.LocalName}\" element cannot contain any nested \"{inner}\" elements."
                    );
                    break;
                }
            }
        }
    }

    private void CheckReferencesOfIds(XElement root)
    {
        foreach (XElement element in root.Descendants())
        {
            if (
                element.Name.Namespace == M
                && (string?)element.Attribute("xref") is { } reference
                && !_ids.ContainsKey(reference.Trim())
            )
                Missing(element, "xref");
            if (element.Name.Namespace != H)
                continue;
            foreach (string attribute in s_ariaReferences)
            {
                if (element.Attribute(attribute) is { } value && Vocabularies.Split(value.Value).Any(id => !_ids.ContainsKey(id)))
                    Missing(element, attribute);
            }

            switch (element.Name.LocalName)
            {
                case "label" when (string?)element.Attribute("for") is { } target:
                    if (!_ids.TryGetValue(target, out XElement? control))
                        Missing(element, "for");
                    else if (
                        control.Name.LocalName
                            is not ("button" or "input" or "meter" or "output" or "progress" or "select" or "textarea")
                            && !control.Name.LocalName.Contains('-', StringComparison.Ordinal)
                        || (string?)control.Attribute("type") == "hidden"
                    )
                        _context.Schema(_path, element, "The \"for\" attribute of a \"label\" must refer to a form control.");
                    break;
                case "output" when element.Attribute("for") is { } parts:
                    if (Vocabularies.Split(parts.Value).Any(id => !_ids.ContainsKey(id)))
                        Missing(element, "for");
                    break;
                case "input" when (string?)element.Attribute("list") is { } list:
                    if (!_ids.TryGetValue(list, out XElement? options) || options.Name != H + "datalist")
                        _context.Schema(_path, element, "The \"list\" attribute must refer to a \"datalist\" element.");
                    break;
                case "td" or "th" when element.Attribute("headers") is { } headers:
                    XElement? table = element.Ancestors(H + "table").FirstOrDefault();
                    if (
                        Vocabularies
                            .Split(headers.Value)
                            .Any(id =>
                                !_ids.TryGetValue(id, out XElement? cell)
                                || cell.Name != H + "th"
                                || cell.Ancestors(H + "table").FirstOrDefault() != table
                            )
                    )
                        _context.Schema(
                            _path,
                            element,
                            "The \"headers\" attribute must refer to \"th\" elements in the same table."
                        );
                    break;
            }

            if (
                (string?)element.Attribute("form") is { } form
                && s_formParts.Contains(element.Name.LocalName)
                && (!_ids.TryGetValue(form, out XElement? holder) || holder.Name != H + "form")
            )
                _context.Schema(_path, element, "The \"form\" attribute must refer to a \"form\" element.");
        }

        void Missing(XElement at, string attribute) =>
            _context.Schema(
                _path,
                at,
                $"The {attribute} attribute must refer to elements in the same document (target ID missing)"
            );
    }

    private void CheckViewport(XElement root)
    {
        List<XElement> all =
        [
            .. root.Elements(H + "head").Elements(H + "meta").Where(meta => (string?)meta.Attribute("name") == "viewport"),
        ];
        if (_item is not { IsFixedLayout: true })
        {
            foreach (XElement one in _item is null ? [] : all)
                _context.Usage("HTM-060b", _path, one, "The viewport of a document whose text flows is not used.");
            return;
        }

        if (all.Count == 0)
        {
            _context.Error("HTM-046", _path, root, "A document of fixed layout has no \"viewport\" meta element.");
            return;
        }

        foreach (XElement more in all.Skip(1))
            _context.Usage("HTM-060a", _path, more, "Only the first \"viewport\" meta element is used.");
        string text = (string?)all[0].Attribute("content") ?? "";
        if (Viewports.Parse(text) is not { } values)
        {
            _context.Error("HTM-047", _path, all[0], $"'{text}' is not a valid viewport.");
            return;
        }

        foreach (string name in (string[])["width", "height"])
        {
            if (!values.TryGetValue(name, out List<string>? value))
            {
                _context.Error("HTM-056", _path, all[0], $"The viewport has no \"{name}\".");
                continue;
            }

            if (value.Count > 1)
                _context.Error("HTM-059", _path, all[0], $"The viewport has more than one \"{name}\".");
            if (value.Any(one => one != "device-" + name && !NumberPattern().IsMatch(one)))
                _context.Error("HTM-057", _path, all[0], $"The \"{name}\" of the viewport is not a number.");
        }
    }

    private void CheckMath(XElement math)
    {
        if (math.Attribute("alttext") is null && !math.Descendants(M + "annotation-xml").Any())
            _context.Usage("ACC-009", _path, math, "The formula has no text for those who cannot see it.");
        foreach (XElement element in math.Descendants().Where(one => one.Name.Namespace == M))
        {
            if (
                element.Name.LocalName == "math"
                && element.Parent!.Name.Namespace == M
                && element.Parent.Name.LocalName != "annotation-xml"
            )
                _context.Schema(_path, element, "element \"math\" not allowed here");
            if (element.Name.LocalName == "annotation-xml")
            {
                CheckAnnotation(element);
                continue;
            }

            if (Vocabularies.MathPresentation.Contains(element.Name.LocalName))
                continue;
            XElement? annotation = element.Ancestors(M + "annotation-xml").FirstOrDefault();
            if (
                (annotation is null || !IsContentMath((string?)annotation.Attribute("encoding")))
                && element.Parent!.Name.Namespace == M
                && (
                    element.Parent.Name.LocalName is "math" or "annotation-xml"
                    || Vocabularies.MathPresentation.Contains(element.Parent.Name.LocalName)
                )
            )
                _context.Schema(_path, element, $"element \"{element.Name.LocalName}\" not allowed here");
        }
    }

    private void CheckAnnotation(XElement annotation)
    {
        string encoding = (string?)annotation.Attribute("encoding") ?? "";
        string? name = (string?)annotation.Attribute("name");
        if (IsContentMath(encoding))
        {
            if (name is null)
                _context.Schema(_path, annotation, "element \"annotation-xml\" missing required attribute \"name\"");
            else if (name != "contentequiv")
                _context.Schema(_path, annotation, "value of attribute \"name\" is invalid; must be equal to \"contentequiv\"");
        }
        else if (
            annotation.Elements().Any(child => child.Name.Namespace == H)
            && encoding.ToLowerInvariant() is not ("application/xhtml+xml" or "text/html")
        )
        {
            _context.Schema(
                _path,
                annotation,
                "value of attribute \"encoding\" is invalid; must be equal to \"application/xhtml+xml\" or \"text/html\""
            );
        }
    }

    private static bool IsContentMath(string? encoding) =>
        encoding?.ToLowerInvariant() is "mathml-content" or "application/mathml-content+xml";

    private void CheckFeatures(XElement root)
    {
        if (_item is null || _context.IsEpub2)
            return;
        foreach (XElement element in root.DescendantsAndSelf())
        {
            string name = element.Name.LocalName;
            if (
                (
                    name == "script"
                    && (
                        MediaTypes.Clean((string?)element.Attribute("type")) is var type
                        // epubcheck does not count a module as a script.
                        && (type.Length == 0 || (type != "module" && MediaTypes.IsScript(type)))
                    )
                )
                || (element.Name.Namespace == H && name == "form")
                || element
                    .Attributes()
                    .Any(one => one.Name.Namespace == XNamespace.None && EventPattern().IsMatch(one.Name.LocalName))
            )
                _item.Features.Add("scripted");
            if (element.Name == S + "svg" && root.Name.Namespace == H)
                _item.Features.Add("svg");
            else if (element.Name == M + "math")
                _item.Features.Add("mathml");
            else if (element.Name == Ops + "switch")
                _item.Features.Add("switch");
        }
    }

    [GeneratedRegex("""href\s*=\s*["']([^"']*)["']""")]
    private static partial Regex HrefPattern();

    [GeneratedRegex(@"^text/html;\s*charset=utf-8$", RegexOptions.IgnoreCase)]
    private static partial Regex ContentTypePattern();

    [GeneratedRegex(@"^data-[^\WA-Z0-9.\-][^A-Z:]*$")]
    private static partial Regex DataPattern();

    [GeneratedRegex(@"^[0-9]*\.?[0-9]+$")]
    private static partial Regex NumberPattern();

    [GeneratedRegex("^on[a-z]+$")]
    private static partial Regex EventPattern();
}

/// <summary>The value of a <c>viewport</c> meta element.</summary>
internal static partial class Viewports
{
    /// <summary>The values by their names; null when it is malformed.</summary>
    internal static Dictionary<string, List<string>>? Parse(string text)
    {
        string value = string.Join('=', text.Split('=', StringSplitOptions.TrimEntries));
        if (value.Length == 0 || value[0] is ',' or ';' || value[^1] is ',' or ';')
            return null;
        var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string part in value.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string[] both = part.Split('=');
            if (both.Length > 2 || both[0].Length == 0 || (both.Length == 2 && both[1].Length == 0))
                return null;
            if (!values.TryGetValue(both[0], out List<string>? all))
                values[both[0]] = all = [];
            all.Add(both.Length == 2 ? both[1] : "");
        }

        return values;
    }
}
