using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The rules of the navigation document and of the NCX.</summary>
internal static class NavigationRules
{
    private static readonly XNamespace H = HtmlGrammar.Html;
    private static readonly XNamespace Ops = HtmlGrammar.Ops;
    private static readonly XNamespace Ncx = PackageGrammar.Ncx;

    internal static void Check(ValidationContext context, string path, XElement root)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (XElement nav in root.Descendants(H + "nav"))
        {
            string[] types = Vocabularies.Split((string?)nav.Attribute(Ops + "type"));
            if (types.Length == 0)
                continue;
            foreach (string type in types)
            {
                counts[type] = counts.GetValueOrDefault(type) + 1;
                if (counts[type] == 2 && type is "toc" or "page-list" or "landmarks")
                    context.Schema(path, nav, $"Multiple occurrences of the \"{type}\" nav element");
            }

            CheckNav(context, path, nav, types);
        }

        if (!counts.ContainsKey("toc"))
            context.Schema(path, root, "Exactly one \"toc\" nav element must be present");
    }

    private static void CheckNav(ValidationContext context, string path, XElement nav, string[] types)
    {
        XElement? heading = null,
            list = null;
        foreach (XElement child in nav.Elements())
        {
            string name = child.Name.LocalName;
            if (
                child.Name.Namespace == H
                && name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "hgroup"
                && heading is null
                && list is null
            )
            {
                heading = child;
                if (!HasText(child))
                    context.Schema(path, child, "Heading elements must contain text");
            }
            else if (child.Name == H + "ol" && list is null)
            {
                list = child;
                CheckList(context, path, child);
            }
            else if (name is not ("script" or "template"))
            {
                context.Schema(path, child, $"element \"{name}\" not allowed here; a nav holds a heading and an \"ol\"");
            }
        }

        if (list is null)
            context.Schema(path, nav, "element \"nav\" incomplete; missing required element \"ol\"");
        if (heading is null && !types.Any(type => type is "toc" or "page-list" or "landmarks"))
            context.Schema(
                path,
                nav,
                "nav elements other than \"toc\", \"page-list\" and \"landmarks\" must have a heading as their first child"
            );
        foreach (string type in types.Where(type => type is "page-list" or "landmarks"))
        {
            if (nav.Descendants(H + "ol").Skip(1).Any())
                context.Warn("RSC-017", path, nav, $"A \"{type}\" nav should contain no nested sublists");
        }

        if (types.Contains("landmarks"))
            CheckLandmarks(context, path, nav);
    }

    private static void CheckList(ValidationContext context, string path, XElement list)
    {
        List<XElement> items = [.. list.Elements(H + "li")];
        if (items.Count == 0)
            context.Schema(path, list, "element \"ol\" incomplete; missing required element \"li\"");
        foreach (XElement item in items)
        {
            XElement? label = item.Elements().FirstOrDefault(),
                inner = item.Element(H + "ol");
            if (label is null)
            {
                context.Schema(path, item, "element \"li\" incomplete; missing required element \"a\" or \"span\"");
            }
            else if (label.Name == H + "ol")
            {
                context.Schema(path, label, "element \"ol\" not allowed yet; expected element \"a\" or \"span\"");
            }
            else if (label.Name == H + "a" || label.Name == H + "span")
            {
                if (!HasText(label))
                    context.Schema(
                        path,
                        label,
                        label.Name.LocalName == "a"
                            ? "Anchors within nav elements must contain text"
                            : "Spans within nav elements must contain text"
                    );
                foreach (XElement span in label.Descendants(H + "span").Where(span => !HasText(span)))
                    context.Schema(path, span, "Spans within nav elements must contain text");
                if (label.Name.LocalName == "span" && inner is null)
                    context.Schema(path, item, "element \"li\" incomplete; missing required element \"ol\"");
            }
            else
            {
                context.Schema(
                    path,
                    label,
                    $"element \"{label.Name.LocalName}\" not allowed here; expected element \"a\" or \"span\""
                );
            }

            foreach (XElement extra in item.Elements().Skip(1))
            {
                if (extra != inner)
                    context.Schema(path, extra, $"element \"{extra.Name.LocalName}\" not allowed here; expected element \"ol\"");
            }

            if (inner is not null)
                CheckList(context, path, inner);
        }
    }

    private static void CheckLandmarks(ValidationContext context, string path, XElement nav)
    {
        var seen = new Dictionary<(string, string), XElement>();
        var told = new HashSet<XElement>();
        foreach (XElement link in nav.Descendants(H + "a"))
        {
            string[] types = Vocabularies.Split((string?)link.Attribute(Ops + "type"));
            if (types.Length == 0)
                context.Schema(path, link, "Missing epub:type attribute on anchor inside \"landmarks\" nav element");
            foreach (string type in types)
            {
                (string, string) key = (type.ToLowerInvariant(), ((string?)link.Attribute("href") ?? "").Trim());
                if (seen.TryAdd(key, link))
                    continue;
                foreach (XElement one in (XElement[])[seen[key], link])
                {
                    if (told.Add(one))
                        context.Schema(
                            path,
                            one,
                            "Another landmark was found with the same epub:type and same reference to the same resource"
                        );
                }
            }
        }
    }

    private static bool HasText(XElement element) =>
        element.Value.Any(letter => !char.IsWhiteSpace(letter))
        || element
            .DescendantsAndSelf()
            .Any(one =>
                ((string?)one.Attribute("alt") ?? (string?)one.Attribute("title") ?? (string?)one.Attribute("aria-label") ?? "")
                    .Trim()
                    .Length > 0
            );

    internal static void CheckNcx(ValidationContext context, Publication book, string path, XElement root)
    {
        Identifiers.Check(context, path, root);
        PackageGrammar.Toc.Check(context, path, root);
        foreach (XElement label in root.Descendants(Ncx + "text").Where(text => text.Value.Trim().Length == 0))
            context.Usage("NCX-006", path, label, "The label is empty.");
        string? uid = root.Elements(Ncx + "head")
            .Elements(Ncx + "meta")
            .Where(meta => (string?)meta.Attribute("name") == "dtb:uid")
            .Select(meta => (string?)meta.Attribute("content"))
            .FirstOrDefault();
        if (uid is not null && book.UniqueIdentifier is { } identifier && uid.Trim() != identifier)
            context.Error(
                "NCX-001",
                path,
                root,
                $"The identifier '{uid}' of the NCX is not that of the package document, '{identifier}'."
            );
        else if (uid is not null && uid != uid.Trim())
            context.Usage("NCX-004", path, root, "The identifier of the NCX has spaces around it.");
        foreach (XElement content in root.Descendants(Ncx + "content"))
        {
            if ((string?)content.Attribute("src") is { } src && BookUrl.Check(context, path, content, src) is { } url)
                book.Links.Add(new Link(LinkKind.NcxTarget, path, content, url));
        }
    }
}
