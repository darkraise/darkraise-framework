using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The rules of the package document.</summary>
internal sealed partial class PackageRules(ValidationContext context, Publication book, string path)
{
    private static readonly XNamespace Opf = PackageGrammar.Opf;
    private static readonly XNamespace Dc = PackageGrammar.Dc;
    private static readonly HashSet<string> s_layouts = ["pre-paginated", "reflowable", "roll"];

    private Vocabularies _words = null!;
    private XElement _root = null!;
    private string? _layout;
    private Dictionary<string, XElement> _ids = null!;

    internal void Check(XmlFile file)
    {
        _root = file.Root;
        string version = ((string?)_root.Attribute("version") ?? "").Trim();
        if (_root.Name.NamespaceName == "http://openebook.org/namespaces/oeb-package/1.0/")
        {
            CheckOldPackage();
            return;
        }

        if (_root.Name != Opf + "package")
        {
            context.Schema(path, _root, $"element \"{_root.Name.LocalName}\" not allowed anywhere; expected element \"package\"");
            return;
        }

        if (_root.Attribute("version") is null)
        {
            if (context.IsAlone)
                context.Schema(path, _root, "element \"package\" missing required attribute \"version\"");
            else
                context.Error("OPF-001", path, _root, "The package document has no version.");
            return;
        }

        if (version is not ("2.0" or "3.0"))
            context.Error("OPF-001", path, _root, $"There is no EPUB of the version '{version}'.");
        context.IsEpub2 = !version.StartsWith('3');
        CheckDoctype(file);
        _ids = Identifiers.Check(context, path, _root);
        _words = Vocabularies.Read(context, path, context.IsEpub2 ? null : _root.Attribute("prefix"), isPackage: true);
        (context.IsEpub2 ? PackageGrammar.Epub2 : PackageGrammar.Epub3).Check(context, path, _root);
        foreach (XAttribute language in _root.DescendantsAndSelf().Attributes(XNamespace.Xml + "lang"))
            Languages.Check(context, path, language, language.Value, mayBeEmpty: true);

        CheckUniqueIdentifier();
        ReadManifest();
        ReadSpine();
        CheckMetadata();
        CheckFallbacks();
        CheckGuide();
        if (context.IsEpub2)
            return;
        CheckMetaProperties();
        CheckLinks();
        CheckRendition();
        CheckOverlays();
        CheckCollections();
        if (_root.Element(Opf + "bindings") is { } bindings)
            context.Warn("RSC-017", path, bindings, "The \"bindings\" element is deprecated.");
        foreach (XElement old in Metas().Where(meta => meta.Attribute("name") is not null))
            context.Usage("OBS-001", path, old, "The OPF 2 \"meta\" element is outdated.");
    }

    private void CheckOldPackage()
    {
        context.Error("OPF-001", path, _root, "The book is of OEBPS 1.2 and no EPUB.");
        foreach (XElement item in _root.Descendants().Where(one => one.Name.LocalName == "item"))
        {
            switch (MediaTypes.Clean((string?)item.Attribute("media-type")))
            {
                case MediaTypes.Css:
                    context.Warn("OPF-039", path, item, "A style sheet of OEBPS 1.2 is of the type 'text/x-oeb1-css'.");
                    break;
                case MediaTypes.Xhtml or "text/html":
                    context.Warn("OPF-038", path, item, "A document of OEBPS 1.2 is of the type 'text/x-oeb1-document'.");
                    break;
            }
        }
    }

    private IEnumerable<XElement> Metas() => _root.Elements(Opf + "metadata").Elements(Opf + "meta");

    private void CheckDoctype(XmlFile file)
    {
        if (!file.HasDoctype)
            return;
        if (file.PublicId is { } id && !id.StartsWith("+//ISBN 0-9673008-1-9//DTD OEB 1.2 Package//EN", StringComparison.Ordinal))
            context.Error("HTM-009", path, null, $"The document type '{id}' does not go with a package document.");
    }

    private void CheckUniqueIdentifier()
    {
        string? id = ((string?)_root.Attribute("unique-identifier"))?.Trim();
        if (id is null)
        {
            context.Error("OPF-048", path, _root, "The package has no \"unique-identifier\" attribute.");
            return;
        }

        XElement? element = _ids.GetValueOrDefault(id);
        if (element is null || element.Name != Dc + "identifier")
        {
            if (context.IsEpub2)
                context.Error("OPF-030", path, _root, $"There is no identifier with the id '{id}'.");
            else
                context.Schema(
                    path,
                    _root,
                    "package element unique-identifier attribute does not resolve to a dc:identifier element"
                );
            return;
        }

        book.UniqueIdentifier = element.Value.Trim();
    }

    private void ReadManifest()
    {
        int covers = 0,
            navigations = 0;
        foreach (XElement element in _root.Elements(Opf + "manifest").Elements(Opf + "item"))
        {
            string id = ((string?)element.Attribute("id") ?? "").Trim(),
                href = (string?)element.Attribute("href") ?? "",
                type = MediaTypes.OfManifest((string?)element.Attribute("media-type"));
            string[] properties = Vocabularies.Split((string?)element.Attribute("properties"));
            BookUrl? url = BookUrl.Check(context, path, element, href);
            if (href.Contains(' ', StringComparison.Ordinal))
                url = BookUrl.Resolve(path, href.Replace(" ", "%20", StringComparison.Ordinal));
            if (url is not { } target)
                continue;
            if (target.Kind == UrlKind.Data)
            {
                context.Error("RSC-029", path, element, "An item of the manifest may not be a data: URL.");
                book.ById.TryAdd(id, new ManifestItem(element, id, target, type));
                continue;
            }

            var item = new ManifestItem(element, id, target with { Fragment = null }, type)
            {
                Fallback = ((string?)element.Attribute("fallback"))?.Trim(),
                FallbackStyle = ((string?)element.Attribute("fallback-style"))?.Trim(),
                Overlay = ((string?)element.Attribute("media-overlay"))?.Trim(),
                Properties = [.. properties],
            };
            if (target.Fragment is not null)
                context.Error("OPF-091", path, element, $"An item of the manifest has no fragment: '{href}'.");
            if (target.Kind == UrlKind.Local && target.Path == path)
                context.Error("OPF-099", path, element, "The manifest may not name the package document.");
            if (!book.ByPath.TryAdd(target.Path, item))
                context.Error("OPF-074", path, element, $"The manifest names '{target.Path}' more than once.");
            book.Items.Add(item);
            book.ById.TryAdd(id, item);
            if (target.Kind == UrlKind.Local)
                FileNames.Check(context, target.Path, book.Files is null);
            CheckMediaType(item);
            foreach (string word in properties)
            {
                CheckProperty(element, word, Vocabularies.ItemProperties, []);
                if (word == "cover-image")
                {
                    if (++covers == 2)
                        context.Schema(path, element, "Multiple occurrences of the \"cover-image\" property.");
                    if (!MediaTypes.IsImage(type))
                        context.Error("OPF-012", path, element, $"The property \"cover-image\" is not for the type '{type}'.");
                }
                else if (word == "nav")
                {
                    navigations++;
                    if (type != MediaTypes.Xhtml)
                    {
                        context.Schema(path, element, "the Navigation Document must be of the \"application/xhtml+xml\" type");
                        context.Error("OPF-012", path, element, $"The property \"nav\" is not for the type '{type}'.");
                    }
                }
                else if (
                    word is "mathml" or "scripted" or "svg" or "switch" or "remote-resources"
                    && !MediaTypes.IsContentDocument(type, isEpub2: false)
                    && !(word == "remote-resources" && type is MediaTypes.Css or MediaTypes.Smil)
                )
                {
                    context.Error("OPF-012", path, element, $"The property \"{word}\" is not for the type '{type}'.");
                }
            }
        }

        if (!context.IsEpub2 && navigations != 1 && _root.Element(Opf + "manifest") is { } manifest)
            context.Schema(path, manifest, "Exactly one manifest item must declare the \"nav\" property");
    }

    private void CheckMediaType(ManifestItem item)
    {
        if (MediaTypes.IsOld(item.MediaType))
            context.Usage("OPF-090", path, item.Element, $"The type '{item.MediaType}' has another name now.");
        if (!context.IsEpub2)
            return;
        switch (item.MediaType)
        {
            case "text/html":
                context.Warn("OPF-035", path, item.Element, "The type 'text/html' is not for documents of EPUB.");
                break;
            case "text/x-oeb1-document" or "text/x-oeb1-css":
                context.Warn("OPF-037", path, item.Element, $"The type '{item.MediaType}' is deprecated.");
                break;
        }
    }

    private void CheckProperty(XObject at, string word, HashSet<string> known, HashSet<string>? rendition)
    {
        if (!_words.TryResolve(context, path, at, word, out string prefix, out string name))
            return;
        if ((prefix.Length == 0 && !known.Contains(name)) || (prefix == "rendition" && rendition?.Contains(name) == false))
            context.Error("OPF-027", path, at, $"The property '{word}' is not defined.");
    }

    private void ReadSpine()
    {
        XElement? spine = _root.Element(Opf + "spine");
        if (spine is null)
            return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool isLinear = false;
        foreach (XElement element in spine.Elements(Opf + "itemref"))
        {
            string id = ((string?)element.Attribute("idref") ?? "").Trim();
            bool linear = ((string?)element.Attribute("linear"))?.Trim() != "no";
            isLinear |= linear;
            string[] properties = Vocabularies.Split((string?)element.Attribute("properties"));
            foreach (string word in properties)
            {
                CheckProperty(element, word, Vocabularies.ItemRefProperties, Vocabularies.RenditionItemRefProperties);
                if (word is "rendition:spread-portrait" or "rendition:align-x-center")
                    context.Warn("OPF-086", path, element, $"The property '{word}' is deprecated.");
                else if (
                    word.StartsWith("rendition:flow-", StringComparison.Ordinal)
                    || word.StartsWith("rendition:orientation-", StringComparison.Ordinal)
                    || word.StartsWith("rendition:spread-", StringComparison.Ordinal)
                )
                    context.Usage("OBS-001", path, element, $"the \"{word}\" property is outdated");
            }

            foreach (string group in (string[])["layout", "orientation", "spread", "flow", "page-spread"])
            {
                IEnumerable<string> same = properties
                    .Select(word => word.StartsWith("rendition:", StringComparison.Ordinal) ? word[10..] : word)
                    .Where(word => word.StartsWith(group + "-", StringComparison.Ordinal))
                    .Distinct();
                if (same.Count() > 1)
                    context.Schema(path, element, $"Properties \"{string.Join("\", \"", same)}\" are mutually exclusive");
            }

            if (!book.ById.TryGetValue(id, out ManifestItem? item))
            {
                if (id.Length > 0)
                {
                    context.Error("OPF-049", path, element, $"The manifest has no item with the id '{id}'.");
                    if (!context.IsEpub2)
                        context.Schema(
                            path,
                            element,
                            "itemref element idref attribute does not resolve to a manifest item element"
                        );
                }

                continue;
            }

            if (!seen.Add(id))
            {
                if (context.IsEpub2)
                    context.Error("OPF-034", path, element, $"The spine has the item '{id}' more than once.");
                else
                    context.Schema(path, element, "Itemref refers to the same manifest entry as a previous itemref");
                continue;
            }

            item.SpinePlace = book.Spine.Count;
            item.IsLinear = linear;
            CheckLayout(element, item, properties);
            book.Spine.Add(item);
            CheckSpineType(element, item);
        }

        if (!isLinear && spine.HasElements)
            context.Error("OPF-033", path, spine, "The spine has no linear document.");
        CheckTocAttribute(spine);
    }

    private void CheckLayout(XElement element, ManifestItem item, string[] properties)
    {
        _layout ??= GlobalLayout() ?? "";
        foreach (string word in properties)
        {
            if (_layout == "roll" && word is "rendition:layout-pre-paginated" or "rendition:layout-reflowable")
                context.Schema(path, element, $"\"{word}\" must not be used in roll publications");
        }

        bool isPaginated =
            properties.Contains("rendition:layout-pre-paginated")
            || (!properties.Contains("rendition:layout-reflowable") && _layout == "pre-paginated");
        if (!isPaginated)
        {
            foreach (string word in properties.Where(one => one.Contains("page-spread-", StringComparison.Ordinal)))
                context.Usage("OPF-100", path, element, $"The property '{word}' is only for documents of fixed layout.");
        }

        if (!isPaginated && _layout != "roll")
            return;
        book.FallbackOf(
            item,
            one =>
            {
                one.IsFixedLayout = true;
                return false;
            }
        );
    }

    private void CheckSpineType(XElement element, ManifestItem item)
    {
        if (MediaTypes.IsContentDocument(item.MediaType, context.IsEpub2) || item.MediaType == "text/html")
            return;
        if (context.IsEpub2 && (MediaTypes.IsImage(item.MediaType) || item.MediaType is MediaTypes.Css or "text/x-oeb1-css"))
        {
            context.Error("OPF-042", path, element, $"A file of the type '{item.MediaType}' may not be in the spine.");
            return;
        }

        if (item.Fallback is null)
            context.Error("OPF-043", path, element, $"The type '{item.MediaType}' in the spine needs a fallback.");
        else if (book.FallbackOf(item, one => MediaTypes.IsContentDocument(one.MediaType, context.IsEpub2)) is null)
            context.Error("OPF-044", path, element, $"No fallback of '{item.Id}' is a content document.");
    }

    private void CheckTocAttribute(XElement spine)
    {
        if (((string?)spine.Attribute("page-map"))?.Trim() is { } map && context.IsEpub2 && !book.ById.ContainsKey(map))
            context.Warn("OPF-063", path, spine, $"The manifest has no item with the id '{map}' for the page map.");
        string? toc = ((string?)spine.Attribute("toc"))?.Trim();
        if (toc is null)
        {
            if (!context.IsEpub2 && book.Items.Any(item => item.MediaType == MediaTypes.Ncx))
                context.Schema(path, spine, "spine element toc attribute must be set when an NCX is included in the publication");
            return;
        }

        if (!book.ById.TryGetValue(toc, out ManifestItem? item))
        {
            context.Error("OPF-049", path, spine, $"The manifest has no item with the id '{toc}'.");
            if (!context.IsEpub2)
                context.Schema(path, spine, "spine element toc attribute does not resolve to an item");
        }
        else if (item.MediaType != MediaTypes.Ncx)
        {
            context.Error("OPF-050", path, spine, $"The table of contents is of the type '{item.MediaType}' and not an NCX.");
            if (context.IsEpub2)
                context.Error("CHK-008", item.Path, null, "The file was not checked as a table of contents.");
            if (!context.IsEpub2)
                context.Schema(path, spine, "spine element toc attribute must reference the NCX manifest item");
        }
        else if (!context.IsEpub2)
        {
            context.Usage("OBS-001", path, spine, "the OPF 2 NCX navigation is outdated");
        }
    }

    private void CheckMetadata()
    {
        XElement? metadata = _root.Element(Opf + "metadata");
        if (metadata is null)
            return;
        foreach (XElement element in metadata.Descendants().Where(one => one.Name.Namespace == Dc))
        {
            string name = element.Name.LocalName,
                value = element.Value.Trim();
            if (value.Length == 0)
            {
                if (!context.IsEpub2)
                    context.Schema(
                        path,
                        element,
                        $"character content of element \"dc:{name}\" invalid; must be a string with length at least 1"
                    );
                else if (name == "identifier" || name == "language")
                    context.Schema(path, element, $"element \"dc:{name}\" is empty");
                else if (name == "date")
                    context.Error("OPF-054", path, element, "The date is empty.");
                else
                    context.Warn("OPF-055", path, element, $"The element \"dc:{name}\" is empty.");
                continue;
            }

            switch (name)
            {
                case "identifier":
                    bool isUuid =
                        value.StartsWith("urn:uuid:", StringComparison.OrdinalIgnoreCase)
                        || string.Equals((string?)element.Attribute(Opf + "scheme"), "uuid", StringComparison.OrdinalIgnoreCase);
                    string uuid = value.StartsWith("urn:uuid:", StringComparison.OrdinalIgnoreCase) ? value[9..] : value;
                    if (isUuid && !UuidPattern().IsMatch(uuid))
                        context.Warn("OPF-085", path, element, $"'{value}' is not a valid UUID.");
                    break;
                case "language":
                    Languages.Check(context, path, element, element.Value, mayBeEmpty: false);
                    break;
                case "date" when !IsDate(value):
                    if (context.IsEpub2)
                        context.Error("OPF-054", path, element, $"'{value}' is not a date.");
                    else
                        context.Warn("OPF-053", path, element, $"The date '{value}' does not follow recommended syntax.");
                    break;
                case "creator"
                or "contributor"
                    when (string?)element.Attribute(Opf + "role") is { } role
                        && !Relators.Contains(role)
                        && !role.StartsWith("oth.", StringComparison.Ordinal):
                    context.Error("OPF-052", path, element, $"There is no role '{role}'.");
                    break;
            }
        }

        if (!context.IsEpub2)
            return;
        foreach (string name in (string[])["identifier", "title", "language"])
        {
            if (!metadata.Descendants(Dc + name).Any())
                context.Schema(path, metadata, $"element \"metadata\" incomplete; missing required element \"dc:{name}\"");
        }
    }

    private void CheckFallbacks()
    {
        var followed = new HashSet<ManifestItem>();
        foreach (ManifestItem item in book.Items)
        {
            if (item.FallbackStyle is { } style && context.IsEpub2 && !book.ById.ContainsKey(style))
                context.Error("OPF-041", path, item.Element, $"There is no item '{style}' for the fallback style.");
            if (item.Fallback is not { } fallback)
                continue;
            if (!book.ById.ContainsKey(fallback))
            {
                context.Error("OPF-040", path, item.Element, $"There is no item '{fallback}' for the fallback.");
                continue;
            }

            var chain = new HashSet<ManifestItem>();
            ManifestItem? one = item;
            while (one is not null && !followed.Contains(one) && chain.Add(one))
                one = book.ById.GetValueOrDefault(one.Fallback ?? "");
            if (one is not null && chain.Contains(one))
                context.Error("OPF-045", path, item.Element, $"The fallbacks of '{item.Id}' go in a circle.");
            followed.UnionWith(chain);
        }
    }

    private void CheckGuide()
    {
        if (_root.Element(Opf + "guide") is not { } guide)
            return;
        if (!context.IsEpub2)
            context.Usage("OBS-001", path, guide, "the OPF 2 \"guide\" element is outdated");
        List<XElement> references = [.. guide.Elements(Opf + "reference")];
        foreach (
            IGrouping<(string, string), XElement> same in references.GroupBy(one =>
                (((string?)one.Attribute("type") ?? "").Trim().ToLowerInvariant(), ((string?)one.Attribute("href") ?? "").Trim())
            )
        )
        {
            if (same.Count() < 2)
                continue;
            foreach (XElement one in same)
                context.Warn(
                    "RSC-017",
                    path,
                    one,
                    "Duplicate \"reference\" elements with the same \"type\" and \"href\" attributes"
                );
        }

        if (!context.IsEpub2)
            return;
        foreach (XElement reference in references)
        {
            if (
                (string?)reference.Attribute("href") is not { } href
                || BookUrl.Check(context, path, reference, href) is not { Kind: UrlKind.Local } url
            )
                continue;
            if (book.Find(url.Path) is not { } item)
            {
                context.Error("OPF-031", path, reference, $"The guide names '{url.Path}', which is not in the manifest.");
                if (book.Files?.ContainsKey(url.Path) == false)
                    context.Error("RSC-007", path, reference, $"There is no file '{url.Path}'.");
            }
            else if (!MediaTypes.IsContentDocument(item.MediaType, isEpub2: true))
            {
                context.Error("OPF-032", path, reference, $"The guide names '{url.Path}', which is no document.");
            }
        }
    }

    private void CheckCollections()
    {
        foreach (XElement collection in _root.Descendants(Opf + "collection"))
        {
            context.Usage("OBS-001", path, collection, "the \"collection\" element is outdated");
            foreach (string role in Vocabularies.Split((string?)collection.Attribute("role")))
            {
                if (role == "manifest" && collection.Parent!.Name != Opf + "collection")
                    context.Schema(path, collection, "A manifest collection must be the child of another collection");
                if (role.Contains(':', StringComparison.Ordinal) && BookUrl.Resolve(path, role).Kind is UrlKind.Invalid)
                    context.Warn("OPF-070", path, collection, $"The role '{role}' is not a valid URL.");
            }
        }
    }

    // The profiles of ISO 8601 for the web: a year, a month, a day, or a time of a day with its zone.
    private static bool IsDate(string text)
    {
        Match match = DatePattern().Match(text);
        if (!match.Success)
            return false;
        int year = Number(1),
            month = match.Groups[2].Success ? Number(2) : 1,
            day = match.Groups[3].Success ? Number(3) : 1;
        return month is >= 1 and <= 12
            && day >= 1
            && day <= DateTime.DaysInMonth(Math.Clamp(year, 1, 9999), month)
            && (!match.Groups[4].Success || (Number(4) < 24 && Number(5) < 60 && (!match.Groups[6].Success || Number(6) < 60)));

        int Number(int group) => int.Parse(match.Groups[group].Value, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(
        @"^([0-9]{4})(?:-([0-9]{2})(?:-([0-9]{2})(?:T([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.[0-9]+)?)?(?:Z|[+-][0-9]{2}:[0-9]{2}))?)?)?$"
    )]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")]
    private static partial Regex UuidPattern();

    // The relators of MARC 21 (https://www.loc.gov/marc/relators/relaterm.html).
    private static readonly HashSet<string> Relators = Vocabularies.Words(
        """
        abr acp act adi adp aft anc anl anm ann ant ape apl app aqt arc ard arr art asg asn ato att auc aud aue aui aup aus aut bdd bjd bka
        bkd bkp blw bnd bpd brd brl bsl cad cas ccp chr clb cli cll clr clt cmm cmp cmt cnd cng cns coe col com con cop cor cos cot cou cov
        cpc cpe cph cpl cpt cre crp crr crt csl csp cst ctb cte ctg ctr cts ctt cur cwt dbd dbp dfd dfe dft dgc dgg dgs dis djo dln dnc dnr
        dpc dpt drm drt dsr dst dtc dte dtm dto dub edc edd edm edt egr elg elt eng enj etr evp exp fac fds fld flm fmd fmk fmo fmp fnd fon
        fpy frg gdv gis grt his hnr hst ill ilu ins inv isb itr ive ivr jud jug lbr lbt ldr led lee lel len let lgd lie lil lit lsa lse lso
        ltg ltr lyr mcp mdc med mfp mfr mka mod mon mrb mrk msd mte mtk mup mus mxe nan nrt onp opn org orm orr osp oth own pan pat pbd pbl
        pdr pfr pht plt pma pmn pop ppm ppt pra prc prd pre prf prg prm prn pro prp prs prt prv pta pte ptf pth ptt pup rap rbr rcd rce rcp
        rdd red ren res rev rpc rps rpt rpy rse rsg rsp rsr rst rth rtm rxa sad sce scl scr sde sds sec sfx sgd sgn sht sll sng spk spn spy
        srv std stg stl stm stn str swd tau tcd tch ths tld tlg tlh tlp trc trl tyd tyg uvp vac vdg vfx voc wac wal wam wat wdc wde wfs wft
        win wit wpr wst wts
        """
    );
}
