using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <content>The links and style sheets of XHTML documents.</content>
internal sealed partial class ContentRules
{
    /// <summary>Resolves a link and keeps it for when all documents are read.</summary>
    private void Collect(LinkKind kind, XObject at, string text) => Collect(kind, at, text, hasFallback: false, "");

    private void Collect(LinkKind kind, XObject at, string text, bool hasFallback, string declaredType)
    {
        if (BookUrl.Check(_context, _path, at, text, BaseOf(at)) is not { } url)
            return;
        if (url.Kind == UrlKind.Data && kind is LinkKind.Hyperlink or LinkKind.Navigation)
            _context.Error("RSC-029", _path, at, "A link may not lead to a data: URL.");
        if (url.Kind == UrlKind.Other && kind == LinkKind.Hyperlink && !s_schemes.Contains(url.Scheme))
            _context.Warn("HTM-025", _path, at, $"The scheme '{url.Scheme}' of the link is not registered.");
        if (kind == LinkKind.StyleSheet && url.Kind == UrlKind.Local)
            _book.Sheets.Add((_path, url.Path));
        _book.Links.Add(
            new Link(kind, _path, at, url) { HasFallback = hasFallback, DeclaredType = MediaTypes.Clean(declaredType) }
        );
    }

    private string? BaseOf(XObject at)
    {
        for (XElement? element = at as XElement ?? at.Parent; element is not null; element = element.Parent)
        {
            if ((string?)element.Attribute(XNamespace.Xml + "base") is { } own)
                return own;
        }

        return _base;
    }

    private void CheckLinks(XElement root)
    {
        foreach (XElement element in root.Descendants().Where(one => one.Name.Namespace == H))
        {
            string type = (string?)element.Attribute("type") ?? "";
            switch (element.Name.LocalName)
            {
                case "a" or "area" when (string?)element.Attribute("href") is { } href:
                    bool isNavigation = _item?.Properties.Contains("nav") == true && element.Ancestors(H + "nav").Any();
                    Collect(isNavigation ? LinkKind.Navigation : LinkKind.Hyperlink, element, href);
                    break;
                case "img":
                    LinkKind image = element.Parent?.Name == H + "picture" ? LinkKind.PictureImage : LinkKind.Image;
                    Take(image, "src");
                    TakeSet(image, "srcset", "");
                    break;
                case "source" when element.Parent?.Name == H + "picture":
                    TakeSet(
                        LinkKind.PictureSource,
                        "srcset",
                        type,
                        type.Length > 0 && !MediaTypes.IsCore(MediaTypes.Clean(type))
                    );
                    break;
                case "audio" or "video":
                    CheckMedia(element);
                    break;
                case "track":
                    Take(LinkKind.Track, "src");
                    break;
                case "embed":
                    Take(LinkKind.Embed, "src", type);
                    break;
                case "object" when (string?)element.Attribute("data") is { } data:
                    bool hasFallback = element
                        .Nodes()
                        .Any(node => node is XElement || node is XText { Value: var text } && text.Trim().Length > 0);
                    Collect(LinkKind.Object, element, data, hasFallback, type);
                    break;
                case "iframe":
                    Take(LinkKind.Frame, "src");
                    break;
                case "input" when type.Equals("image", StringComparison.OrdinalIgnoreCase):
                    Take(LinkKind.InputImage, "src");
                    break;
                case "script":
                    Take(LinkKind.Script, "src", type);
                    break;
                case "link" when (string?)element.Attribute("href") is { } sheet:
                    string[] relations = Vocabularies.Split(((string?)element.Attribute("rel"))?.ToLowerInvariant());
                    if (relations.Contains("stylesheet"))
                    {
                        if (relations.Contains("alternate") && ((string?)element.Attribute("title") ?? "").Trim().Length == 0)
                            _context.Error("CSS-015", _path, element, "An alternative style sheet has no title.");
                        Collect(LinkKind.StyleSheet, element, sheet, hasFallback: false, type);
                    }
                    else
                    {
                        Collect(LinkKind.Other, element, sheet);
                    }

                    break;
                case "blockquote" or "q" or "ins" or "del":
                    Take(LinkKind.Citation, "cite");
                    break;
            }

            void Take(LinkKind kind, string attribute, string declared = "")
            {
                if ((string?)element.Attribute(attribute) is { } value && value.Trim().Length > 0)
                    Collect(kind, element, value, hasFallback: false, declared);
            }

            void TakeSet(LinkKind kind, string attribute, string declared, bool hasFallback = false)
            {
                foreach (string url in Sources((string?)element.Attribute(attribute) ?? "").Distinct())
                {
                    if (kind == LinkKind.PictureImage && url == (string?)element.Attribute("src"))
                        continue;
                    Collect(kind, element, url, hasFallback, declared);
                }
            }
        }

        foreach (XElement math in root.Descendants(M + "math"))
        {
            if ((string?)math.Attribute("altimg") is { } picture)
                Collect(LinkKind.Image, math, picture);
        }
    }

    private void CheckMedia(XElement element)
    {
        bool isAudio = element.Name.LocalName == "audio";
        LinkKind kind = isAudio ? LinkKind.Audio : LinkKind.Video;
        if ((string?)element.Attribute("poster") is { Length: > 0 } poster)
            Collect(LinkKind.Poster, element, poster);
        if ((string?)element.Attribute("src") is { Length: > 0 } own)
            Collect(kind, element, own);
        List<XElement> sources = [.. element.Elements(H + "source").Where(one => one.Attribute("src") is not null)];
        // One that every reading system plays is enough.
        bool hasCore = sources.Any(source =>
        {
            BookUrl url = BookUrl.Resolve(_path, (string)source.Attribute("src")!);
            string type = _book.Find(url.Path)?.MediaType ?? MediaTypes.Clean((string?)source.Attribute("type"));
            return MediaTypes.IsCore(type);
        });
        foreach (XElement source in sources)
            Collect(kind, source, (string)source.Attribute("src")!, hasCore, (string?)source.Attribute("type") ?? "");
    }

    // The candidates of a "srcset": each a URL and what it is for.
    private static IEnumerable<string> Sources(string set)
    {
        if (set.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            yield return set;
            yield break;
        }

        int at = 0;
        while (at < set.Length)
        {
            while (at < set.Length && (char.IsWhiteSpace(set[at]) || set[at] == ','))
                at++;
            int start = at;
            while (at < set.Length && !char.IsWhiteSpace(set[at]))
                at++;
            string url = set[start..at];
            if (url.Length > 0)
                yield return url.TrimEnd(',');
            if (!url.EndsWith(','))
            {
                while (at < set.Length && set[at] != ',')
                    at++;
            }
        }
    }

    private void CheckStyles(XElement root)
    {
        if (_item is not null)
        {
            _item.HasStyles = root.Descendants()
                .Any(one =>
                    one.Name.LocalName == "style"
                    || (
                        one.Name == H + "link"
                        && ((string?)one.Attribute("rel") ?? "").Contains("stylesheet", StringComparison.OrdinalIgnoreCase)
                    )
                );
        }

        foreach (XElement element in root.DescendantsAndSelf())
        {
            if (element.Name == H + "style" || element.Name == S + "style")
            {
                if (MediaTypes.Clean((string?)element.Attribute("type")) is "" or MediaTypes.Css)
                    new StyleRules(_context, _path, _book, _item, element, BaseOf(element)).CheckSheet(element.Value);
            }
            else if (element.Name.Namespace == H && element.Attribute("style") is { } style)
            {
                new StyleRules(_context, _path, _book, _item, element, BaseOf(element)).CheckDeclarations(style.Value);
            }

            if (element.Name == H + "link" && element.Attribute("class") is { } classes)
            {
                string[] tags = Vocabularies.Split(classes.Value);
                if (
                    (tags.Contains("vertical") && tags.Contains("horizontal")) || (tags.Contains("day") && tags.Contains("night"))
                )
                    _context.Usage("CSS-005", _path, element, $"The style tags '{classes.Value}' exclude each other.");
            }
        }
    }

    // The schemes that IANA has registered and books use; any other is worth a look.
    private static readonly HashSet<string> s_schemes = Vocabularies.Words(
        """
        about acct callto cid content doi feed fax geo git go gopher im imap info irc ircs isbn iris jabber javascript lastfm ldap ldaps
        magnet mailto maps market message mid mms modem news nfs nntp opaquelocktoken pop pres res rtsp secondlife service sftp sgn sip sips
        skype sms snmp soap spotify ssh steam svn tag tel telnet tftp tn3270 urn view-source wais ws wss xmpp z39.50r z39.50s kindle
        """
    );
}
