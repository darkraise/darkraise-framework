using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Validation;
using static Darkraise.Documents.FictionBook.FictionBookNames;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>
/// The documents of an old book: its text, which is one HTML document, is divided at its page breaks. The parts of it that
/// links lead to are told as numbers of bytes. After foliate-js (MIT; John Factotum).
/// </summary>
internal sealed partial class MobiPages : IMobiPages
{
    private const string StylePath = "style.css";
    private const int MaxLinks = 200_000;
    private const int MaxPages = 20_000;

    private const string Style = """
        p { margin: 0; text-indent: 1em; }
        blockquote { margin: 0 0 0 1em; }
        img { max-width: 100%; }

        """;

    private readonly Encoding _encoding;
    private readonly MobiFiles _files;
    private readonly string _title;
    private readonly string? _language;
    private readonly List<Page> _pages = [];

    internal MobiPages(byte[] bytes, MobiHeader header, MobiFiles files, MobiIndex? contents, BookMetadata metadata)
    {
        (_encoding, _files) = (header.Encoding, files);
        (_title, _language) = (metadata.Title ?? "Untitled", metadata.Languages is [var language, ..] ? language : null);
        string text = Encoding.Latin1.GetString(bytes);
        var places = new SortedSet<int>();
        foreach (Match link in LinkPattern().Matches(text))
        {
            if (places.Count < MaxLinks && int.TryParse(link.Groups[1].Value, CultureInfo.InvariantCulture, out int place))
                places.Add(Math.Min(place, text.Length));
        }

        foreach (MobiIndexEntry entry in contents?.Entries ?? [])
        {
            if (entry.Value(1) is { } place)
                places.Add(Math.Min(place, text.Length));
        }

        Divide(text, places);
        Sections = [.. _pages.Select(page => new BookSection(page.Path, MediaTypes.Xhtml))];
        Resources = [new BookResource(StylePath, MediaTypes.Css)];
        Navigation = MobiNavigation.Read(contents, entry => entry.Value(1) is { } place ? Find(place) : null);
        if (Navigation.Count == 0)
            Navigation = ReadContentsPage();
    }

    public IReadOnlyList<BookSection> Sections { get; }

    public IReadOnlyList<BookResource> Resources { get; }

    public IReadOnlyList<BookNavigationItem> Navigation { get; }

    public byte[]? Read(string path)
    {
        if (path == StylePath)
            return Encoding.UTF8.GetBytes(Style);
        return _pages.Find(page => page.Path == path) is { } found ? Encoding.UTF8.GetBytes(Write(found)) : null;
    }

    private void Divide(string text, SortedSet<int> places)
    {
        var starts = new List<int> { 0 };
        int from = 0;
        foreach (Match pageBreak in BreakPattern().Matches(text))
        {
            if (starts.Count == MaxPages)
                break;
            // What has nothing to show stays with what follows it.
            if (!IsEmpty(text.AsSpan(from, pageBreak.Index - from)))
                starts.Add(pageBreak.Index);
            from = pageBreak.Index;
        }

        if (starts.Count > 1 && IsEmpty(text.AsSpan(starts[^1])))
            starts.RemoveAt(starts.Count - 1);
        for (int i = 0; i < starts.Count; i++)
        {
            int start = starts[i],
                end = i + 1 < starts.Count ? starts[i + 1] : text.Length;
            var names = new Dictionary<int, string>();
            int last = i + 1 < starts.Count ? end - 1 : end;
            string part = MarkupPlaces.Mark(
                text[start..end],
                places.GetViewBetween(start, last).Select(place => place - start),
                _encoding,
                names
            );
            string path = string.Create(CultureInfo.InvariantCulture, $"text/part{i + 1:0000}.xhtml");
            _pages.Add(new Page(path, start, part, names));
        }
    }

    // Whether there is neither a letter nor a picture.
    private static bool IsEmpty(ReadOnlySpan<char> markup)
    {
        while (true)
        {
            int open = markup.IndexOf('<');
            if (!(open < 0 ? markup : markup[..open]).IsWhiteSpace())
                return false;
            if (open < 0)
                return true;
            markup = markup[open..];
            int close = markup.IndexOf('>');
            if (close < 0)
                return true;
            if (markup[..close].Contains("recindex", StringComparison.OrdinalIgnoreCase))
                return false;
            markup = markup[(close + 1)..];
        }
    }

    private (string Path, string? Fragment)? Find(int place)
    {
        int low = 0,
            high = _pages.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_pages[middle].Start <= place)
                low = middle;
            else
                high = middle - 1;
        }

        Page page = _pages[low];
        return (page.Path, page.Names.GetValueOrDefault(place - page.Start));
    }

    private string? LinkTo(string place)
    {
        if (!int.TryParse(place, CultureInfo.InvariantCulture, out int at) || at < 0 || Find(at) is not { } found)
            return null;
        string name = found.Path[(found.Path.LastIndexOf('/') + 1)..];
        return found.Fragment is null ? name : $"{name}#{found.Fragment}";
    }

    private XElement Parse(Page page)
    {
        // The browser of the devices takes the text as Windows does, whatever is said in it.
        string text = _encoding.GetString(Encoding.Latin1.GetBytes(page.Text));
        return LooseXml.Read($"<div>{BreakPattern().Replace(text, "")}</div>", Html, isHtml: true, out _, CancellationToken.None)
            ?? new XElement(Html + "div");
    }

    private string Write(Page page)
    {
        var body = new XElement(Html + "body");
        new MobiMarkup(
            number =>
                int.TryParse(number, CultureInfo.InvariantCulture, out int one) && _files.Find(one - 1L) is { } file
                    ? $"../{file.Path}"
                    : null,
            LinkTo
        ).Fill(body, Parse(page));
        var root = new XElement(
            Html + "html",
            _language is null ? null : new XAttribute("lang", _language),
            _language is null ? null : new XAttribute(XNamespace.Xml + "lang", _language),
            new XElement(
                Html + "head",
                new XElement(Html + "title", _title),
                new XElement(
                    Html + "link",
                    new XAttribute("rel", "stylesheet"),
                    new XAttribute("type", MediaTypes.Css),
                    new XAttribute("href", $"../{StylePath}")
                )
            ),
            body
        );
        return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!DOCTYPE html>\n{root.ToString(SaveOptions.DisableFormatting)}\n";
    }

    // Without an index the page of the contents tells it, by how deep its links stand.
    private List<BookNavigationItem> ReadContentsPage()
    {
        XElement? guide = Parse(_pages[0])
            .Descendants()
            .FirstOrDefault(one =>
                one.Name.LocalName == "reference"
                && ((string?)one.Attribute("type"))?.Contains("toc", StringComparison.OrdinalIgnoreCase) == true
            );
        if (
            !int.TryParse((string?)guide?.Attribute("filepos"), CultureInfo.InvariantCulture, out int place)
            || Find(Math.Max(place, 0)) is not { } found
        )
            return [];
        var roots = new List<BookNavigationItem>();
        var open = new Stack<(int Depth, List<BookNavigationItem> Items)>();
        open.Push((-1, roots));
        foreach (XElement link in Parse(_pages.Find(page => page.Path == found.Path)!).Descendants(Html + "a"))
        {
            string title = Collapse(link.Value);
            if (title.Length == 0 || !int.TryParse((string?)link.Attribute("filepos"), CultureInfo.InvariantCulture, out int at))
                continue;
            int depth = link.Ancestors().Count(one => one.Name.LocalName is "blockquote" or "ul" or "ol");
            while (open.Count > 1 && open.Peek().Depth >= depth)
                open.Pop();
            var children = new List<BookNavigationItem>();
            (string Path, string? Fragment)? target = Find(Math.Max(at, 0));
            open.Peek().Items.Add(new BookNavigationItem(title, target?.Path, target?.Fragment, children));
            open.Push((depth, children));
        }

        return roots;
    }

    [GeneratedRegex("""\bfilepos\s*=\s*["']?(\d{1,10})""", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"<(?>\s*)(?:/(?>\s*))?(?:mbp:)?pagebreak[^<>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakPattern();

    private sealed record Page(string Path, int Start, string Text, Dictionary<int, string> Names);
}
