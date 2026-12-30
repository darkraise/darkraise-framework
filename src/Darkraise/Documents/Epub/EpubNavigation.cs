using System.Xml.Linq;
using Darkraise.Documents.Epub.Format;

namespace Darkraise.Documents.Epub;

internal static class EpubNavigation
{
    public static List<EpubChapter> LoadChapters(EpubFormat format, Func<string, string>? normalizePath = null)
    {
        if (format.Nav != null)
        {
            var tocNav = format.Nav.Body.Navs.SingleOrDefault(item => item.Type == NavNav.Attributes.TypeValues.Toc);
            if (tocNav != null)
            {
                // ReadFormat sets the nav path and NavReader sets Dom for every parsed nav.
                return LoadChaptersFromNav(format.Paths.NavAbsolutePath!, tocNav.Dom!, normalizePath);
            }
        }

        // ReadFormat sets the NCX path whenever it reads an NCX.
        return format.Ncx != null
            ? LoadChaptersFromNcx(format.Paths.NcxAbsolutePath!, format.Ncx.NavMap.NavPoints, normalizePath)
            : [];
    }

    private static List<EpubChapter> LoadChaptersFromNav(
        string navAbsolutePath,
        XElement element,
        Func<string, string>? normalizePath,
        EpubChapter? parentChapter = null
    )
    {
        var result = new List<EpubChapter>();
        var previous = parentChapter;
        var ns = element.Name.Namespace;
        var orderedList = element.Element(ns + NavElements.Ol);
        if (orderedList == null)
        {
            return result;
        }

        foreach (var listItem in orderedList.Elements(ns + NavElements.Li))
        {
            var chapter = new EpubChapter { Parent = parentChapter, Previous = previous };
            if (previous != null)
            {
                previous.Next = chapter;
            }

            // A heading without a link still has the entries under it.
            var link = listItem.Element(ns + NavElements.A) ?? listItem.Element(ns + NavElements.Span);
            if (link != null)
            {
                chapter.Id = link.Attribute("id")?.Value;
                var url = link.Attribute("href")?.Value;
                if (url != null)
                {
                    var href = new Href(url);
                    chapter.RelativePath = href.Path;
                    chapter.HashLocation = href.HashLocation;
                    var absolutePath = chapter.RelativePath.ToAbsolutePath(navAbsolutePath);
                    chapter.AbsolutePath = normalizePath?.Invoke(absolutePath) ?? absolutePath;
                }

                chapter.Title = listItem.Descendants().FirstOrDefault(node => !string.IsNullOrWhiteSpace(node.Value))?.Value;
                if (listItem.Element(ns + NavElements.Ol) != null)
                {
                    chapter.SubChapters = LoadChaptersFromNav(navAbsolutePath, listItem, normalizePath, chapter);
                }
                result.Add(chapter);
                previous = chapter.SubChapters.Count > 0 ? chapter.SubChapters.Last() : chapter;
            }
        }
        return result;
    }

    private static List<EpubChapter> LoadChaptersFromNcx(
        string ncxAbsolutePath,
        IEnumerable<NcxNavPoint> navigationPoints,
        Func<string, string>? normalizePath,
        EpubChapter? parentChapter = null
    )
    {
        var result = new List<EpubChapter>();
        var previous = parentChapter;
        foreach (var navigationPoint in navigationPoints)
        {
            var chapter = new EpubChapter
            {
                Title = navigationPoint.NavLabelText,
                Parent = parentChapter,
                Previous = previous,
            };
            if (previous != null)
            {
                previous.Next = chapter;
            }

            var href = new Href(navigationPoint.ContentSrc);
            chapter.RelativePath = href.Path;
            var absolutePath = href.Path.ToAbsolutePath(ncxAbsolutePath);
            chapter.AbsolutePath = normalizePath?.Invoke(absolutePath) ?? absolutePath;
            chapter.HashLocation = href.HashLocation;
            chapter.SubChapters = LoadChaptersFromNcx(ncxAbsolutePath, navigationPoint.NavPoints, normalizePath, chapter);
            result.Add(chapter);
            previous = chapter.SubChapters.Count > 0 ? chapter.SubChapters.Last() : chapter;
        }
        return result;
    }
}
