using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>What is wrong with where the links of a book lead, when all its files are read.</summary>
internal sealed class LinkRules(ValidationContext context, Publication book)
{
    // A document that says it has remote resources, and has one that may not be remote, has one error and not two.
    private const string WrongRemote = "wrong-remote";

    private readonly HashSet<(string, LinkKind, string)> _told = [];

    internal void Check()
    {
        CheckReach();
        foreach (Link link in book.Links)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            switch (link.Url.Kind)
            {
                case UrlKind.Remote:
                    CheckRemote(link);
                    break;
                case UrlKind.Local when !link.Url.Leaks:
                    CheckLocal(link);
                    break;
                case UrlKind.Data when !IsLinkOnly(link.Kind):
                    CheckType(link, null, link.Url.DataType);
                    break;
            }
        }

        CheckOrder();
        CheckFeatures();
        CheckOverlays();
        CheckActiveClasses();
    }

    private static bool IsLinkOnly(LinkKind kind) =>
        kind is LinkKind.Hyperlink or LinkKind.Navigation or LinkKind.NcxTarget or LinkKind.Citation;

    private void Report(EpubSeverity severity, string id, Link link, string message)
    {
        if (link.At is null)
            context.Add(new EpubFinding(id, severity, message, link.Source, link.Place.Line, link.Place.Column));
        else
            context.Add(severity, id, link.Source, link.At, message);
    }

    private void Error(string id, Link link, string message) => Report(EpubSeverity.Error, id, link, message);

    private static XElement NavigationOf(Link link) =>
        ((XElement)link.At!).Ancestors((XNamespace)HtmlGrammar.Html + "nav").First();

    private static string[] TypesOf(XElement navigation) =>
        Vocabularies.Split((string?)navigation.Attribute((XNamespace)HtmlGrammar.Ops + "type"));

    private void CheckRemote(Link link)
    {
        if (link.Kind is LinkKind.Navigation)
        {
            if (TypesOf(NavigationOf(link)).Intersect(["toc", "landmarks", "page-list"]).Any())
                Error("NAV-010", link, $"The navigation may not lead out of the book: '{link.Url.Path}'.");
            return;
        }

        if (IsLinkOnly(link.Kind))
            return;
        ManifestItem? item = book.Find(link.Url.Path),
            source = book.Find(link.Source);
        source?.Features.Add(WrongRemote);
        string type = item?.MediaType ?? link.DeclaredType;
        bool mayBeRemote =
            link.Kind is LinkKind.Audio or LinkKind.Video or LinkKind.Font or LinkKind.OverlayAudio
            || (link.Kind is LinkKind.Object or LinkKind.Embed && (MediaTypes.IsAudio(type) || MediaTypes.IsVideo(type)));
        if (!mayBeRemote)
        {
            if (link.Kind != LinkKind.Other || item is null || !MediaTypes.IsFont(type))
                Error("RSC-006", link, $"This resource has to be in the book: '{link.Url.Path}'.");
            return;
        }

        source?.Features.Add("remote-resources");
        if (link.Url.Scheme == "http" && _told.Add(("", LinkKind.Other, link.Url.Path)))
            Report(EpubSeverity.Warning, "RSC-031", link, $"The resource should be read over https: '{link.Url.Path}'.");
        if (item is null)
            Error("RSC-008", link, $"The manifest does not name the resource '{link.Url.Path}'.");
        else
            CheckType(link, item, type);
    }

    private void CheckLocal(Link link)
    {
        string path = link.Url.Path;
        ManifestItem? item = book.Find(path);
        if (book.Files?.ContainsKey(path) == false)
        {
            if (item is null)
                Error(
                    link.Kind == LinkKind.StyleSheet && link.At is null ? "RSC-001" : "RSC-007",
                    link,
                    $"There is no file '{path}'."
                );
            return;
        }

        if (book.Files is null && item is null && path != link.Source)
            return;
        if (item is null)
        {
            if (path != link.Source && path != book.PackagePath && link.Kind != LinkKind.Citation)
                Error("RSC-008", link, $"The manifest does not name the file '{path}'.");
            return;
        }

        if (link.Kind is LinkKind.Hyperlink or LinkKind.Navigation or LinkKind.NcxTarget)
        {
            ManifestItem? document = book.FallbackOf(item, one => MediaTypes.IsContentDocument(one.MediaType, context.IsEpub2));
            if (document is null)
            {
                Error("RSC-010", link, $"The link leads to '{path}', which is no content document.");
                return;
            }

            if (item.SpinePlace < 0 && book.Spine.Count > 0 && !(link.Kind == LinkKind.Hyperlink && path == link.Source))
            {
                Error("RSC-011", link, $"The link leads to '{path}', which is not in the spine.");
                return;
            }
        }

        CheckFragment(link, item);
        if (!IsLinkOnly(link.Kind))
            CheckType(link, item, item.MediaType);
    }

    private void CheckFragment(Link link, ManifestItem item)
    {
        string? fragment = link.Url.Fragment;
        if (fragment is null)
        {
            if (link.Kind == LinkKind.SvgUse)
                Report(EpubSeverity.Usage, "RSC-015", link, "The link of a \"use\" element needs a fragment.");
            return;
        }

        if (fragment.Length == 0)
            return;
        if (link.Kind == LinkKind.StyleSheet)
        {
            Report(EpubSeverity.Usage, "RSC-013", link, "A style sheet has no fragments.");
            return;
        }

        if (link.Kind is LinkKind.Image or LinkKind.PictureImage or LinkKind.PictureSource && item.MediaType != MediaTypes.Svg)
        {
            Report(EpubSeverity.Warning, "RSC-009", link, "Only pictures in SVG have fragments.");
            return;
        }

        if (
            link.Kind == LinkKind.OverlayText
            && (fragment.Contains('(', StringComparison.Ordinal) || fragment.Contains('=', StringComparison.Ordinal))
        )
        {
            if (item.MediaType != MediaTypes.Svg)
                Report(
                    EpubSeverity.Warning,
                    "MED-017",
                    link,
                    $"The fragment '{fragment}' should be the identifier of an element."
                );
            else if (
                !fragment.StartsWith("svgView(", StringComparison.Ordinal)
                && !fragment.StartsWith("xywh=", StringComparison.Ordinal)
            )
                Report(EpubSeverity.Warning, "MED-018", link, $"The fragment '{fragment}' is no fragment of SVG.");
            return;
        }

        if (
            item.Ids is null
            || fragment.Contains('(', StringComparison.Ordinal)
            || fragment.Contains(":~:", StringComparison.Ordinal)
            || (fragment.Contains('=', StringComparison.Ordinal) && !item.Ids.ContainsKey(fragment))
        )
            return;
        if (!item.Ids.TryGetValue(fragment, out (int Order, string Element) target))
        {
            if (link.Kind is not (LinkKind.SvgPaint or LinkKind.SvgClip or LinkKind.SvgUse or LinkKind.Other))
                Error("RSC-012", link, $"Fragment identifier is not defined: '{fragment}' in '{item.Path}'.");
            return;
        }

        bool isPaint =
            target.Element
            is "linearGradient"
                or "radialGradient"
                or "pattern"
                or "filter"
                or "mask"
                or "marker"
                or "solidcolor"
                or "hatch"
                or "meshgradient";
        bool isWrong = link.Kind switch
        {
            LinkKind.SvgPaint => !isPaint,
            LinkKind.SvgClip => target.Element != "clipPath",
            LinkKind.Hyperlink => isPaint || target.Element is "symbol" or "clipPath",
            _ => false,
        };
        if (isWrong)
            Report(
                EpubSeverity.Usage,
                "RSC-014",
                link,
                $"The link leads to an element \"{target.Element}\", which is not for it."
            );
    }

    private void CheckType(Link link, ManifestItem? item, string type)
    {
        string name = item?.Path ?? "data:";
        if (
            link.DeclaredType.Length > 0
            && item is not null
            && link.DeclaredType != type
            && link.Kind is LinkKind.Audio or LinkKind.Video or LinkKind.PictureSource or LinkKind.Object or LinkKind.Embed
        )
            Report(
                EpubSeverity.Warning,
                "OPF-013",
                link,
                $"The type '{link.DeclaredType}' of the link is not that of the manifest, '{type}'."
            );
        if (context.IsEpub2 && link.Kind is not (LinkKind.Image or LinkKind.Object))
            return;
        bool isRight = link.Kind switch
        {
            LinkKind.Image or LinkKind.Poster or LinkKind.InputImage => MediaTypes.IsImage(type) && MediaTypes.IsCore(type),
            LinkKind.PictureImage or LinkKind.PictureSource => MediaTypes.IsCore(type),
            LinkKind.Audio => MediaTypes.IsCore(type),
            LinkKind.Video => !MediaTypes.IsAudio(type) || MediaTypes.IsCore(type),
            LinkKind.Object or LinkKind.Embed => MediaTypes.IsCore(type) || MediaTypes.IsVideo(type),
            LinkKind.Frame => MediaTypes.IsContentDocument(type, isEpub2: false),
            LinkKind.OverlayAudio => MediaTypes.IsAudio(type) && MediaTypes.IsCore(type),
            _ => true,
        };
        if (link.Kind == LinkKind.Script)
        {
            if (MediaTypes.IsScript(type))
                Report(EpubSeverity.Usage, "RSC-035", link, "Not every reading system runs scripts.");
            else
                Error("RSC-034", link, $"The script '{name}' is of the type '{type}' and no JavaScript.");
            return;
        }

        if (isRight || link.HasFallback)
        {
            if (link.Kind == LinkKind.Font && item is not null && !MediaTypes.IsCore(type))
                Report(
                    EpubSeverity.Usage,
                    "CSS-007",
                    link,
                    $"The font '{name}' is of the type '{type}', which not every reading system has."
                );
            return;
        }

        switch (link.Kind)
        {
            case LinkKind.PictureImage:
                Error("MED-003", link, $"The \"img\" of a \"picture\" has to be of a core media type: '{name}' is '{type}'.");
                return;
            case LinkKind.PictureSource:
                Error("MED-007", link, $"The \"source\" needs a \"type\" attribute: '{name}' is '{type}'.");
                return;
            case LinkKind.OverlayAudio:
                Error("MED-005", link, $"A recording has to be of a core media type: '{name}' is '{type}'.");
                return;
        }

        if (item is not null && book.FallbackOf(item, one => one != item && MediaTypes.IsCore(one.MediaType)) is not null)
            context.Usage("OBS-001", link.Source, link.At, "a content fallback of the manifest is outdated");
        else
            Error("RSC-032", link, $"The resource '{name}' of the type '{type}' needs a fallback.");
    }

    /// <summary>Checks that what the spine calls no part of the reading order can be reached.</summary>
    private void CheckReach()
    {
        if (context.IsEpub2 || book.Files is null)
            return;
        HashSet<string> targets =
        [
            .. book
                .Links.Where(link => link.Kind is LinkKind.Hyperlink or LinkKind.Navigation && link.Url.Kind == UrlKind.Local)
                .Select(link => link.Url.Path),
        ];
        bool hasScripts = book.Items.Any(one => one.Features.Contains("scripted"));
        foreach (ManifestItem item in book.Spine.Where(one => !one.IsLinear && !targets.Contains(one.Path)))
        {
            if (hasScripts)
                context.Usage(
                    "OPF-096b",
                    book.PackagePath,
                    item.Element,
                    $"No link leads to '{item.Path}', which is not linear; a script may."
                );
            else
                context.Error("OPF-096", book.PackagePath, item.Element, $"No link leads to '{item.Path}', which is not linear.");
        }
    }

    // The table of contents follows the order in which the book is read.
    private void CheckOrder()
    {
        foreach (
            IGrouping<XElement, Link> list in book
                .Links.Where(link => link.Kind == LinkKind.Navigation && link.Url.Kind == UrlKind.Local)
                .GroupBy(NavigationOf)
        )
        {
            if (!TypesOf(list.Key).Contains("toc"))
                continue;
            (int, int) last = (-1, -1);
            foreach (Link link in list)
            {
                if (book.Find(link.Url.Path) is not { SpinePlace: >= 0 } item)
                    continue;
                int order = item.Ids?.GetValueOrDefault(link.Url.Fragment ?? "").Order ?? 0;
                if (link.Url.Fragment is { Length: > 0 } && order == 0)
                    continue;
                if ((item.SpinePlace, order).CompareTo(last) < 0)
                    Report(EpubSeverity.Warning, "NAV-011", link, "The navigation does not follow the reading order.");
                last = (item.SpinePlace, order);
            }
        }

        foreach (
            IGrouping<string, Link> overlay in book
                .Links.Where(link => link.Kind == LinkKind.OverlayText)
                .GroupBy(link => link.Source)
        )
        {
            int last = -1;
            foreach (Link link in overlay.Where(one => ((XElement)one.At!).Name == PackageGrammar.Smil + "text"))
            {
                int order = book.Find(link.Url.Path)?.Ids?.GetValueOrDefault(link.Url.Fragment ?? "").Order ?? 0;
                if (order == 0)
                    continue;
                if (order < last)
                {
                    Report(EpubSeverity.Usage, "MED-015", link, "The overlay does not follow the order of the text.");
                    break;
                }

                last = order;
            }
        }
    }

    /// <summary>Compares what the manifest says that documents have with what they have.</summary>
    private void CheckFeatures()
    {
        if (context.IsEpub2 || book.Files is null)
            return;
        // A style sheet that a document uses has its remote resources too.
        foreach ((string document, string sheet) in book.Sheets)
        {
            if (
                book.Find(sheet)?.Features.Contains("remote-resources") == true
                && book.Find(document)?.MediaType == MediaTypes.Svg
            )
                book.Find(document)!.Features.Add("remote-resources");
        }

        foreach (
            ManifestItem item in book.Items.Where(one =>
                one.Ids is not null || one.MediaType is MediaTypes.Css or MediaTypes.Smil
            )
        )
        {
            foreach (string feature in (string[])["mathml", "remote-resources", "scripted", "svg", "switch"])
            {
                bool isThere = item.Features.Contains(feature),
                    isSaid = item.Properties.Contains(feature);
                if (isThere == isSaid)
                    continue;
                if (isThere)
                    context.Error(
                        "OPF-014",
                        item.Path,
                        null,
                        $"The manifest does not say that the file has the property \"{feature}\"."
                    );
                else if (feature != "remote-resources")
                    context.Error(
                        "OPF-015",
                        item.Path,
                        null,
                        $"The manifest says that the file has the property \"{feature}\", and it has not."
                    );
                else if (item.Features.Contains(WrongRemote))
                    continue;
                else if (item.Features.Contains("scripted"))
                    context.Usage(
                        "OPF-018b",
                        item.Path,
                        null,
                        "The property \"remote-resources\" is needed only when a script reads any."
                    );
                else
                    context.Warn(
                        "OPF-018",
                        item.Path,
                        null,
                        "The manifest says that the file has remote resources, and it has none."
                    );
            }
        }

        bool hasScripts = book.Items.Any(item => item.Features.Contains("scripted"));
        HashSet<string> used = [.. book.Links.Where(link => !IsLinkOnly(link.Kind)).Select(link => link.Url.Path)];
        foreach (ManifestItem item in book.Items.Where(one => one.IsRemote))
        {
            if (item.SpinePlace >= 0)
                context.Error("RSC-006", book.PackagePath, item.Element, "A remote document may not be in the spine.");
            else if (
                used.Contains(item.Path)
                || MediaTypes.IsAudio(item.MediaType)
                || MediaTypes.IsVideo(item.MediaType)
                || MediaTypes.IsFont(item.MediaType)
            )
                continue;
            else if (hasScripts)
                context.Usage(
                    "RSC-006b",
                    book.PackagePath,
                    item.Element,
                    $"The remote resource '{item.Path}' is allowed only when a script reads it."
                );
            else
                context.Error("RSC-006", book.PackagePath, item.Element, $"This resource has to be in the book: '{item.Path}'.");
        }
    }

    private void CheckOverlays()
    {
        if (book.Files is null)
            return;
        var texts = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (Link link in book.Links.Where(one => one.Kind == LinkKind.OverlayText))
        {
            if (!texts.TryGetValue(link.Url.Path, out HashSet<string>? overlays))
                texts[link.Url.Path] = overlays = [];
            overlays.Add(link.Source);
        }

        foreach ((string path, HashSet<string> overlays) in texts)
        {
            if (book.Find(path) is not { } item)
                continue;
            string? own = item.Overlay is { } id ? book.ById.GetValueOrDefault(id)?.Path : null;
            if (overlays.Count > 1)
                context.Error("MED-011", path, null, "More than one media overlay is for the document.");
            if (item.Overlay is null)
                context.Error("MED-010", path, null, "The manifest does not name the media overlay of the document.");
            else if (own is not null && !overlays.Contains(own))
                context.Error(
                    "MED-012",
                    path,
                    null,
                    "The manifest names another media overlay than that which is for the document."
                );
        }

        foreach (ManifestItem item in book.Items)
        {
            if (
                item.Overlay is { } id
                && book.ById.GetValueOrDefault(id) is { MediaType: MediaTypes.Smil }
                && !texts.ContainsKey(item.Path)
            )
                context.Error("MED-013", item.Path, null, "The media overlay that the manifest names is not for the document.");
        }
    }

    private void CheckActiveClasses()
    {
        if (book.Files is null)
            return;
        ILookup<string, string> uses = book.Sheets.ToLookup(one => one.Document, one => one.Sheet, StringComparer.Ordinal);
        foreach (ManifestItem item in book.Items.Where(one => one is { Overlay: not null, Ids: not null }))
        {
            var classes = new HashSet<string>(item.StyledClasses, StringComparer.Ordinal);
            var sheets = new Queue<string>(uses[item.Path]);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (sheets.TryDequeue(out string? sheet))
            {
                if (!seen.Add(sheet) || book.Find(sheet) is not { } file)
                    continue;
                classes.UnionWith(file.StyledClasses);
                foreach (string next in uses[sheet])
                    sheets.Enqueue(next);
            }

            foreach (string? name in (string?[])[book.ActiveClass, book.PlaybackActiveClass])
            {
                if (name is not null && !classes.Contains(name))
                    context.Error(
                        "CSS-030",
                        item.Path,
                        null,
                        $"No style sheet of the document has a rule for the class '{name}'."
                    );
            }

            if (book.ActiveClass is null && classes.Contains("-epub-media-overlay-active"))
                context.Usage(
                    "CSS-029",
                    item.Path,
                    null,
                    "The class \"-epub-media-overlay-active\" is not declared in the package document."
                );
            if (book.PlaybackActiveClass is null && classes.Contains("-epub-media-overlay-playing"))
                context.Usage(
                    "CSS-029",
                    item.Path,
                    null,
                    "The class \"-epub-media-overlay-playing\" is not declared in the package document."
                );
        }
    }
}
