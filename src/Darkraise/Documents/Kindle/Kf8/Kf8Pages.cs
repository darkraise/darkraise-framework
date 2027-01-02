using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.Kindle.Mobi;
using Darkraise.Imaging;
using static Darkraise.Documents.FictionBook.FictionBookNames;

namespace Darkraise.Documents.Kindle.Kf8;

/// <summary>
/// The documents of a KF8 book. Its text holds each document as a skeleton, and behind it the fragments that go into it;
/// styles and drawings follow as flows of their own. After foliate-js (MIT; John Factotum).
/// </summary>
internal sealed partial class Kf8Pages : IKindlePages
{
    private const int MaxLinks = 200_000;
    private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUV";

    private readonly byte[] _text;
    private readonly Encoding _encoding;
    private readonly MobiFiles _files;
    private readonly string _title;
    private readonly (int Width, int Height)? _size;
    private readonly List<Page> _pages = [];
    private readonly List<(int Page, int Start)> _fragments = [];
    private readonly List<Flow> _flows = [];

    internal Kf8Pages(
        byte[] text,
        PalmDatabase database,
        int start,
        MobiHeader header,
        MobiFiles files,
        MobiIndex? contents,
        string title,
        CancellationToken cancellationToken
    )
    {
        (_text, _encoding, _files, _title) = (text, header.Encoding, files, title);
        _size = header.IsFixedLayout ? header.PageSize : null;
        ReadFlows(database, start, header);
        string[] pages = Assemble(
            new MobiIndex(database, start, header.Skeletons, header.Encoding),
            header.Fragments == MobiHeader.None ? null : new MobiIndex(database, start, header.Fragments, header.Encoding),
            cancellationToken
        );

        var places = new SortedSet<int>[pages.Length];
        for (int i = 0; i < places.Length; i++)
            places[i] = [];
        int count = 0;
        foreach (string page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (Match link in PlacePattern().Matches(page))
            {
                if (count++ < MaxLinks && FindPlace(Number(link.Groups[1]), Number(link.Groups[2])) is { } place)
                    places[place.Page].Add(place.At);
            }
        }

        foreach (MobiIndexEntry entry in contents?.Entries ?? [])
        {
            if (FindPlace(entry) is { } place)
                places[place.Page].Add(place.At);
        }

        for (int i = 0; i < pages.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var names = new Dictionary<int, string>();
            int body = Math.Max(pages[i].IndexOf("<body", StringComparison.OrdinalIgnoreCase), 0);
            // A link to what is before the text leads to the whole document.
            string marked = MarkupPlaces.Mark(pages[i], places[i].Where(place => place > body), _encoding, names);
            _pages.Add(new Page(string.Create(CultureInfo.InvariantCulture, $"text/part{i + 1:0000}.xhtml"), marked, names));
        }

        Sections =
        [
            .. _pages.Select(page => new BookSection(page.Path, MediaTypes.Xhtml) { IsFixedLayout = header.IsFixedLayout }),
        ];
        Resources = [.. _flows.Where(flow => flow.Length > 0).Select(flow => new BookResource(flow.Path, flow.Type))];
        Navigation = MobiNavigation.Read(
            contents,
            entry => FindPlace(entry) is { } place ? (_pages[place.Page].Path, NameOf(place)) : null
        );
    }

    public IReadOnlyList<BookSection> Sections { get; }

    public IReadOnlyList<BookResource> Resources { get; }

    public IReadOnlyList<BookNavigationItem> Navigation { get; }

    public byte[]? Read(string path)
    {
        if (_pages.Find(page => page.Path == path) is { } found)
            return Encoding.UTF8.GetBytes(Write(found));
        return _flows.Find(flow => flow.Path == path) is { Length: > 0 } flow
            ? Encoding.UTF8.GetBytes(ReplaceLinks(TextOf(flow)))
            : null;
    }

    private static int Number(Group digits)
    {
        long value = 0;
        foreach (char digit in digits.ValueSpan)
            value = Math.Min((value * 32) + Digits.IndexOf(char.ToUpperInvariant(digit), StringComparison.Ordinal), int.MaxValue);
        return (int)value;
    }

    private void ReadFlows(PalmDatabase database, int start, MobiHeader header)
    {
        var ends = new List<(int Start, int End)> { (0, _text.Length) };
        if (header.Flows < database.Count)
        {
            var reader = new BigEndianReader(database.Record(start + (int)header.Flows));
            if (reader.Has("FDST"u8))
            {
                uint count = reader.Number(8);
                for (int i = 0; i < count && reader.IsThere(12 + (i * 8L), 8); i++)
                {
                    (uint from, uint to) = (reader.Number(12 + (i * 8)), reader.Number(16 + (i * 8)));
                    if (from > to || to > _text.Length)
                        throw PalmDatabase.Damaged("its flows are not valid");
                    if (i == 0)
                        ends.Clear();
                    ends.Add(((int)from, (int)to));
                }
            }
        }

        if (ends.Sum(flow => (long)flow.End - flow.Start) > _text.Length)
            throw PalmDatabase.Damaged("its flows overlap");
        Body = ends[0];
        for (int i = 1; i < ends.Count; i++)
        {
            (int from, int to) = ends[i];
            ReadOnlySpan<byte> text = _text.AsSpan(from, to - from);
            bool isDrawing = text.TrimStart(" \t\r\n"u8).StartsWith("<"u8) && text.IndexOf("<svg"u8) >= 0;
            string path = string.Create(
                CultureInfo.InvariantCulture,
                $"{(isDrawing ? "images/drawing" : "styles/style")}{i:0000}.{(isDrawing ? "svg" : "css")}"
            );
            _flows.Add(new Flow(path, isDrawing ? MediaTypes.Svg : MediaTypes.Css, from, to - from));
        }
    }

    private (int Start, int End) Body { get; set; }

    private string[] Assemble(MobiIndex skeletons, MobiIndex? fragments, CancellationToken cancellationToken)
    {
        var pages = new List<string>();
        int next = 0;
        long used = 0;
        foreach (MobiIndexEntry skeleton in skeletons.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = skeleton.Value(1) ?? 0,
                start = skeleton.Value(6) ?? throw Damaged(),
                length = skeleton.Value(6, 1) ?? throw Damaged();
            long at = (long)start + length;
            // Each part of the text is in one document only.
            used += length;
            if (at > Body.End || used > _text.Length || count > (fragments?.Entries.Count ?? 0) - next)
                throw Damaged();
            using var page = new PageBuilder(_text.AsMemory(start, length));
            for (int i = 0; i < count; i++, next++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                MobiIndexEntry fragment = fragments!.Entries[next];
                int size = fragment.Value(6, 1) ?? throw Damaged();
                if (
                    !int.TryParse(fragment.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int into)
                    || into < start
                    || size > Body.End - at
                    || (used += size) > _text.Length
                )
                    throw Damaged();
                into = page.Insert(into - start, _text.AsSpan((int)at, size));
                _fragments.Add((pages.Count, into));
                at += size;
            }

            pages.Add(page.Finish());
        }

        return pages.Count == 0 ? throw Damaged() : [.. pages];
    }

    private static MalformedFileException Damaged() => PalmDatabase.Damaged("the parts of its text are not valid");

    private (int Page, int At)? FindPlace(int fragment, int offset) =>
        fragment < _fragments.Count
            ? (_fragments[fragment].Page, (int)Math.Min((long)_fragments[fragment].Start + offset, int.MaxValue))
            : null;

    private (int Page, int At)? FindPlace(MobiIndexEntry entry) =>
        entry.Value(6) is { } fragment ? FindPlace(fragment, entry.Value(6, 1) ?? 0) : null;

    private string? NameOf((int Page, int At) place) => _pages[place.Page].Names.GetValueOrDefault(place.At);

    private string TextOf(Flow flow) => _encoding.GetString(_text, flow.Start, flow.Length);

    // Everything that can be linked to lies in a folder beside the others.
    private string ReplaceLinks(string text) =>
        text.Contains("kindle:", StringComparison.OrdinalIgnoreCase)
            ? LinkPattern().Replace(text, link => PathOf(link.Value) is { } path ? path : link.Value)
            : text;

    /// <summary>What a link of Kindle leads to, seen from any document; null when that is nothing.</summary>
    private string? PathOf(string link)
    {
        Match place = PlacePattern().Match(link);
        if (place.Success)
        {
            if (FindPlace(Number(place.Groups[1]), Number(place.Groups[2])) is not { } found)
                return null;
            string? name = NameOf(found);
            return $"../{_pages[found.Page].Path}{(name is null ? "" : $"#{name}")}";
        }

        Match file = FilePattern().Match(link);
        if (!file.Success)
            return null;
        int number = Number(file.Groups[2]);
        if (file.Groups[1].Value.Equals("embed", StringComparison.OrdinalIgnoreCase))
            return _files.Find(number - 1L) is { } resource ? $"../{resource.Path}" : null;
        return number >= 1 && number <= _flows.Count && _flows[number - 1].Length > 0 ? $"../{_flows[number - 1].Path}" : null;
    }

    private string Write(Page page)
    {
        string text = _encoding.GetString(Encoding.Latin1.GetBytes(page.Text));
        XElement root = LooseXml.Read(text, Html, isHtml: true, out _, CancellationToken.None) ?? new XElement(Html + "html");
        if (root.Name.LocalName != "html")
            root = new XElement(Html + "html", new XElement(Html + "body", root));
        var gone = new Dictionary<XElement, XNode[]>();
        foreach (XElement element in root.DescendantsAndSelf().ToArray())
        {
            foreach (XAttribute attribute in element.Attributes().ToArray())
            {
                string name = attribute.Name.LocalName;
                if (name is "aid" or "cid" || name.StartsWith("data-Amzn", StringComparison.OrdinalIgnoreCase))
                    attribute.Remove();
                else if (attribute.Value.Contains("kindle:", StringComparison.OrdinalIgnoreCase))
                    Replace(element, attribute, gone);
            }

            if (gone.ContainsKey(element))
                continue;
            // The other files of the book as it once was are not there.
            if (element.Name == Html + "link" && (string?)element.Attribute("href") is not (['.', '.', '/', ..] or null))
            {
                gone.Add(element, []);
                continue;
            }

            if (element.Name == Html + "a" && element.Attribute("name") is { } old)
            {
                if (element.Attribute("id") is null)
                    element.Add(new XAttribute("id", old.Value));
                old.Remove();
            }

            if (element.Name == Html + "style" && !element.HasElements)
                element.Value = ReplaceLinks(element.Value);
        }

        XElement head = root.Element(Html + "head") ?? new XElement(Html + "head");
        if (head.Parent is null)
            root.AddFirst(head);
        if (head.Element(Html + "title") is not { } title)
            head.AddFirst(title = new XElement(Html + "title"));
        if (string.IsNullOrWhiteSpace(title.Value))
            title.Value = _title;
        // The text has the encoding of the book no more.
        foreach (XElement meta in head.Elements(Html + "meta"))
        {
            if (
                meta.Attribute("charset") is not null
                || string.Equals((string?)meta.Attribute("http-equiv"), "content-type", StringComparison.OrdinalIgnoreCase)
            )
                gone.TryAdd(meta, []);
        }

        TreeChanges.Apply(gone);
        head.AddFirst(new XElement(Html + "meta", new XAttribute("charset", "utf-8")));
        if (_size is { } size && !head.Elements(Html + "meta").Any(meta => (string?)meta.Attribute("name") == "viewport"))
        {
            head.Add(
                new XElement(
                    Html + "meta",
                    new XAttribute("name", "viewport"),
                    new XAttribute(
                        "content",
                        string.Create(CultureInfo.InvariantCulture, $"width={size.Width}, height={size.Height}")
                    )
                )
            );
        }

        return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!DOCTYPE html>\n{root.ToString(SaveOptions.DisableFormatting)}\n";
    }

    private void Replace(XElement element, XAttribute attribute, Dictionary<XElement, XNode[]> gone)
    {
        string value = attribute.Value;
        if (value.StartsWith("kindle:", StringComparison.OrdinalIgnoreCase))
        {
            if (PathOf(value) is { } path)
                attribute.Value = path;
            else if (element.Name.LocalName is "img" or "image" or "link")
                gone.TryAdd(element, []);
            else
                attribute.Remove();
            return;
        }

        attribute.Value = ReplaceLinks(value);
    }

    [GeneratedRegex("kindle:pos:fid:([0-9A-V]{1,10}):off:([0-9A-V]{1,10})", RegexOptions.IgnoreCase)]
    private static partial Regex PlacePattern();

    [GeneratedRegex("kindle:(flow|embed):([0-9A-V]{1,10})", RegexOptions.IgnoreCase)]
    private static partial Regex FilePattern();

    [GeneratedRegex("""kindle:[a-z]+:[^"'()\s<>]*""", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    private sealed record Page(string Path, string Text, Dictionary<int, string> Names);

    private sealed record Flow(string Path, string Type, int Start, int Length);
}
