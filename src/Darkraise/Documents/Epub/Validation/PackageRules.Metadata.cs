using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <content>The rules of the properties that EPUB 3 describes a book with.</content>
internal sealed partial class PackageRules
{
    private void CheckMetaProperties()
    {
        var counts = new Dictionary<(string?, string), int>();
        int modified = 0;
        var refines = new Dictionary<XElement, XElement>();
        foreach (XElement meta in Metas().Where(one => one.Attribute("name") is null))
        {
            string property = (string?)meta.Attribute("property") ?? "",
                value = meta.Value.Trim();
            if (value.Length == 0)
                context.Schema(
                    path,
                    meta,
                    "character content of element \"meta\" invalid; must be a string with length at least 1"
                );
            string? target = CheckRefines(meta);
            XElement? refined = target is null ? null : _ids.GetValueOrDefault(target);
            if (refined is not null)
                refines[meta] = refined;
            CheckWord(meta, "scheme", known: []);
            if (!CheckWord(meta, "property", Vocabularies.MetaProperties))
                continue;
            property = property.Trim();
            counts[(target, property)] = counts.GetValueOrDefault((target, property)) + 1;
            CheckProperty(
                meta,
                property,
                value,
                target is not null || meta.Attribute("refines") is not null,
                refined,
                counts[(target, property)]
            );
            if (property == "dcterms:modified" && meta.Attribute("refines") is null)
            {
                modified++;
                if (!ModifiedPattern().IsMatch(value) || !IsDate(value))
                    context.Schema(path, meta, "dcterms:modified illegal syntax (expecting: \"CCYY-MM-DDThh:mm:ssZ\")");
            }
        }

        if (modified != 1 && _root.Element(Opf + "metadata") is { } metadata)
            context.Schema(path, metadata, "package dcterms:modified meta element must occur exactly once");
        CheckCycles(refines);
        foreach (XElement subject in _root.Elements(Opf + "metadata").Elements(Dc + "subject"))
        {
            string id = ((string?)subject.Attribute("id") ?? "").Trim();
            int authorities = counts.GetValueOrDefault((id, "authority")),
                terms = counts.GetValueOrDefault((id, "term"));
            if (authorities > 1 || terms > 1)
                context.Schema(
                    path,
                    subject,
                    "Only one pair of authority and term properties can be associated with a dc:subject"
                );
            else if (authorities > terms)
                context.Schema(
                    path,
                    subject,
                    "A term property must be associated with a dc:subject when an authority is specified"
                );
            else if (terms > authorities)
                context.Schema(
                    path,
                    subject,
                    "An authority property must be associated with a dc:subject when a term is specified"
                );
        }
    }

    /// <summary>The identifier that an element refines; null when there is none.</summary>
    private string? CheckRefines(XElement element)
    {
        if ((string?)element.Attribute("refines") is not { } text)
            return null;
        text = text.Trim();
        BookUrl url = BookUrl.Resolve(path, text);
        if (url.Kind != UrlKind.Local || url.Leaks)
        {
            context.Schema(path, element, "@refines must be a relative URL");
            return null;
        }

        if (url.Fragment is null)
        {
            if (book.Find(url.Path) is not null)
                context.Warn(
                    "RSC-017",
                    path,
                    element,
                    "@refines should instead refer to a file by using a fragment identifier pointing to its manifest item"
                );
            return null;
        }

        if (url.Path != path)
            return null;
        if (!_ids.ContainsKey(url.Fragment))
            context.Schema(path, element, $"@refines missing target id: \"{url.Fragment}\"");
        return url.Fragment;
    }

    private bool CheckWord(XElement element, string attribute, HashSet<string> known)
    {
        if ((string?)element.Attribute(attribute) is not { } text)
            return false;
        string[] words = Vocabularies.Split(text);
        if (words.Length == 0)
        {
            context.Schema(path, element, $"value of attribute \"{attribute}\" is invalid; must be a string matching a property");
            return false;
        }

        if (words.Length > 1)
        {
            context.Schema(path, element, $"value of attribute \"{attribute}\" is invalid; it is a list");
            context.Error(
                "OPF-025",
                path,
                element,
                $"The attribute \"{attribute}\" has '{text}'; only one value must be specified."
            );
            return false;
        }

        if (!_words.TryResolve(context, path, element, words[0], out string prefix, out string name))
            return false;
        bool isKnown = prefix switch
        {
            "" => known.Contains(name),
            "rendition" => Vocabularies.RenditionProperties.Contains(name),
            "media" => Vocabularies.MediaProperties.Contains(name),
            "dcterms" => Vocabularies.TermsProperties.Contains(name),
            "a11y" => Vocabularies.AccessibilityProperties.Contains(name),
            _ => true,
        };
        if (!isKnown)
            context.Error("OPF-027", path, element, $"The property '{words[0]}' is not defined.");
        return isKnown;
    }

    private void CheckProperty(XElement meta, string property, string value, bool isRefining, XElement? refined, int count)
    {
        string? target = refined?.Name.Namespace == Dc ? refined.Name.LocalName : null;
        string? targetProperty = refined?.Name == Opf + "meta" ? ((string?)refined.Attribute("property"))?.Trim() : null;
        (bool isRight, string? message) = property switch
        {
            "authority" or "term" => (target == "subject", $"Property \"{property}\" must refine a \"subject\" property."),
            "belongs-to-collection" => (
                !isRefining || targetProperty == "belongs-to-collection",
                "Property \"belongs-to-collection\" can only refine other \"belongs-to-collection\" properties."
            ),
            "collection-type" => (
                targetProperty == "belongs-to-collection",
                "Property \"collection-type\" must refine a \"belongs-to-collection\" property."
            ),
            "identifier-type" => (
                target is "identifier" or "source",
                "Property \"identifier-type\" must refine an \"identifier\" or \"source\" property."
            ),
            "role" => (
                target is "creator" or "contributor" or "publisher",
                "Property \"role\" must refine a \"creator\", \"contributor\", or \"publisher\" property."
            ),
            "source-of" => (target == "source", "The \"source-of\" property must refine a \"source\" property."),
            "title-type" => (target == "title", "Property \"title-type\" must refine a \"title\" property."),
            _ => (true, null),
        };
        if (!isRight)
            context.Schema(path, meta, message!);
        if (
            count == 2
            && property
                is "collection-type"
                    or "display-seq"
                    or "file-as"
                    or "group-position"
                    or "identifier-type"
                    or "source-of"
                    or "title-type"
        )
            context.Schema(path, meta, $"\"{property}\" cannot be declared more than once to refine the same expression.");
        switch (property)
        {
            case "meta-auth":
                context.Warn("RSC-017", path, meta, "Use of the meta-auth property is deprecated.");
                break;
            case "source-of":
                context.Usage("OBS-001", path, meta, "the \"source-of\" property is outdated");
                if (value != "pagination")
                    context.Schema(path, meta, "The \"source-of\" property must have the value \"pagination\"");
                break;
        }
    }

    private void CheckCycles(Dictionary<XElement, XElement> refines)
    {
        var followed = new HashSet<XElement>();
        foreach (XElement start in refines.Keys)
        {
            var chain = new HashSet<XElement>();
            XElement? one = start;
            while (one is not null && !followed.Contains(one) && chain.Add(one))
                one = refines.GetValueOrDefault(one);
            if (one is not null && chain.Contains(one))
            {
                context.Error("OPF-065", path, start, "The metadata refine each other in a circle.");
                return;
            }

            followed.UnionWith(chain);
        }
    }

    private void CheckLinks()
    {
        foreach (XElement link in _root.Descendants(Opf + "link"))
        {
            string[] relations = Vocabularies.Split((string?)link.Attribute("rel")),
                properties = Vocabularies.Split((string?)link.Attribute("properties"));
            bool isMetadata = link.Parent!.Name == Opf + "metadata" && link.Parent.Parent == _root;
            CheckRefines(link);
            if (isMetadata && link.Attribute("rel") is null)
                context.Schema(path, link, "element \"link\" missing required attribute \"rel\"");
            if ((string?)link.Attribute("hreflang") is { } language)
                Languages.Check(context, path, link, language, mayBeEmpty: true);
            foreach (string word in relations)
            {
                CheckProperty(link, word, Vocabularies.LinkRelations, []);
                if (word is "marc21xml-record" or "mods-record" or "onix-record" or "xmp-record" or "xml-signature")
                    context.Warn("OPF-086", path, link, $"The relation \"{word}\" is deprecated.");
            }

            foreach (string word in properties)
                CheckProperty(link, word, ["onix", "xmp"], null);
            string type = MediaTypes.Clean((string?)link.Attribute("media-type"));
            if (relations.Contains("alternate") && relations.Length > 1)
                context.Error("OPF-089", path, link, "The relation \"alternate\" does not go with another.");
            if ((string?)link.Attribute("href") is not { } href || BookUrl.Check(context, path, link, href) is not { } url)
                continue;
            if (url.Kind == UrlKind.Data)
            {
                context.Error("RSC-029", path, link, "A link of the package document may not be a data: URL.");
                continue;
            }

            if (url.Kind == UrlKind.Local && url.Path == path && url.Fragment is not null)
            {
                context.Error("OPF-098", path, link, $"A link may not lead to an element of the package document: '{href}'.");
                continue;
            }

            bool needsType = relations.Contains("record") || relations.Contains("voicing");
            if (type.Length == 0 && url.Kind == UrlKind.Local && isMetadata)
                context.Error("OPF-093", path, link, "A link to a file of the book needs a \"media-type\" attribute.");
            else if (type.Length == 0 && needsType)
                context.Error(
                    "OPF-094",
                    path,
                    link,
                    $"A link with the relation \"{relations[0]}\" needs a \"media-type\" attribute."
                );
            if (relations.Contains("record") && link.Attribute("refines") is not null)
                context.Schema(path, link, "A \"record\" link must not have a \"refines\" attribute");
            if (relations.Contains("voicing"))
            {
                if (link.Attribute("refines") is null)
                    context.Schema(path, link, "A \"voicing\" link must have a \"refines\" attribute");
                if (type.Length > 0 && !MediaTypes.IsAudio(type))
                    context.Error("OPF-095", path, link, $"A \"voicing\" link leads to a sound and not to '{type}'.");
            }

            if (url.Kind == UrlKind.Local && isMetadata && book.Files?.ContainsKey(url.Path) == false)
                context.Warn("RSC-007w", path, link, $"There is no file '{url.Path}'.");
        }
    }

    private string? GlobalLayout() =>
        Metas()
            .Where(meta => meta.Attribute("refines") is null && (string?)meta.Attribute("property") == "rendition:layout")
            .Select(meta => meta.Value.Trim())
            .FirstOrDefault();

    private void CheckRendition()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement meta in Metas())
        {
            string property = ((string?)meta.Attribute("property") ?? "").Trim(),
                value = meta.Value.Trim();
            if (!property.StartsWith("rendition:", StringComparison.Ordinal))
                continue;
            bool isGlobal = meta.Attribute("refines") is null;
            if (isGlobal && !seen.Add(property))
                context.Schema(
                    path,
                    meta,
                    $"The \"{property}\" property must not occur more than one time {(property == "rendition:viewport" ? "as a global value" : "in the package document")}"
                );
            HashSet<string>? values = property switch
            {
                "rendition:layout" => s_layouts,
                "rendition:flow" => ["paginated", "scrolled-continuous", "scrolled-doc", "auto"],
                "rendition:orientation" => ["landscape", "portrait", "auto"],
                "rendition:spread" => ["none", "landscape", "portrait", "both", "auto"],
                _ => null,
            };
            if (property == "rendition:viewport")
            {
                context.Warn("OPF-086", path, meta, $"The property \"{property}\" is deprecated.");
                if (!ViewportPattern().IsMatch(value))
                    context.Schema(
                        path,
                        meta,
                        "The value of the \"rendition:viewport\" property must be of the form \"width=x, height=y\""
                    );
                continue;
            }

            if (values is null)
                continue;
            if (!isGlobal)
                context.Schema(path, meta, $"The \"{property}\" property must not be set with a \"refines\" attribute");
            if (!values.Contains(value))
                context.Schema(
                    path,
                    meta,
                    $"The value of the \"{property}\" property must be one of: {string.Join(", ", values)}"
                );
            if (property == "rendition:spread" && value == "portrait")
                context.Warn("OPF-086", path, meta, "The value \"portrait\" of the \"rendition:spread\" property is deprecated.");
            else if (property != "rendition:layout")
                context.Usage("OBS-001", path, meta, $"the \"{property}\" property is outdated");
        }
    }

    private void CheckOverlays()
    {
        foreach (string name in (string[])["active-class", "playback-active-class"])
        {
            List<XElement> all = [.. Metas().Where(meta => ((string?)meta.Attribute("property"))?.Trim() == "media:" + name)];
            if (all.Count > 1)
                context.Schema(path, all[1], $"The '{name}' property must not occur more than one time in the package metadata");
            foreach (XElement meta in all)
            {
                if (meta.Attribute("refines") is not null)
                    context.Schema(path, meta, $"@refines must not be used with the media:{name} property");
                if (Vocabularies.Split(meta.Value).Length > 1)
                    context.Schema(path, meta, $"the '{name}' property must define a single class name");
            }

            string? value = all.FirstOrDefault()?.Value.Trim();
            if (name == "active-class")
                book.ActiveClass = value;
            else
                book.PlaybackActiveClass = value;
        }

        var durations = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        foreach (XElement meta in Metas().Where(one => ((string?)one.Attribute("property"))?.Trim() == "media:duration"))
        {
            string of = ((string?)meta.Attribute("refines") ?? "").Trim().TrimStart('#');
            if (!Epub.Overlays.SmilClock.TryParse(meta.Value.Trim(), out TimeSpan duration))
                context.Schema(path, meta, "The value of the media:duration property must be a valid SMIL3 clock value");
            durations[of] = duration;
        }

        var overlays = new HashSet<string>(StringComparer.Ordinal);
        foreach (ManifestItem item in book.Items.Where(one => one.Overlay is not null))
        {
            if (!MediaTypes.IsContentDocument(item.MediaType, isEpub2: false))
                context.Schema(
                    path,
                    item.Element,
                    "The media-overlay attribute is only allowed on XHTML and SVG content documents."
                );
            if (!book.ById.TryGetValue(item.Overlay!, out ManifestItem? overlay))
                context.Schema(path, item.Element, "The media-overlay attribute does not resolve to an item");
            else if (overlay.MediaType != MediaTypes.Smil)
                context.Schema(path, item.Element, "The media overlay must be of the \"application/smil+xml\" type");
            else if (overlays.Add(overlay.Id) && !durations.ContainsKey(overlay.Id))
                context.Schema(
                    path,
                    overlay.Element,
                    "item media:duration meta element not set (expecting: meta property='media:duration' refines='#id')"
                );
        }

        if (overlays.Count == 0 && durations.Count == 0)
            return;
        if (!durations.TryGetValue("", out TimeSpan total))
            context.Schema(path, _root, "global media:duration meta element not set");
        else if (Math.Abs(total.TotalSeconds - durations.Where(one => one.Key.Length > 0).Sum(one => one.Value.TotalSeconds)) > 1)
            context.Warn("MED-016", path, _root, "The duration of the book is not the sum of the durations of its overlays.");
    }

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$")]
    private static partial Regex ModifiedPattern();

    [GeneratedRegex(@"^\s*(?:width\s*=\s*[0-9.]+\s*,\s*height|height\s*=\s*[0-9.]+\s*,\s*width)\s*=\s*[0-9.]+\s*$")]
    private static partial Regex ViewportPattern();
}
