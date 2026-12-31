using System.Globalization;
using System.Text;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.Kindle.Ion;
using Darkraise.Documents.Kindle.Mobi;
using Darkraise.Imaging;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

/// <summary>
/// The documents of a KFX file, which has no HTML: its elements, with a text and a look each, become those of XHTML, and its
/// styles a style sheet. Each of its sections is a document.
/// </summary>
internal sealed class KfxPages : IKindlePages
{
    private const string StylePath = "style.css";
    private const int DefaultOrder = 351;
    private const int MaxElements = 1 << 22;
    private const int MaxAddress = 4096;

    // The format gives every distance itself.
    private const string Reset = """
        body { line-height: 1.2; }
        p, h1, h2, h3, h4, h5, h6, ul, ol, figure { margin: 0; }
        h1, h2, h3, h4, h5, h6, th { font-size: 1em; font-weight: inherit; }
        th { text-align: inherit; }
        img { max-width: 100%; }
        .picture { display: block; }
        .whole img { margin: 0 auto; max-height: 100vh; }

        """;

    private readonly KfxFiles _files;
    private readonly KindleOptions _options;
    private readonly string _title;
    private readonly int[] _sections;
    private readonly Dictionary<string, int> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<long, Place> _places = [];
    private readonly Dictionary<long, SortedSet<int>> _targets = [];
    private readonly Dictionary<int, string> _links = [];
    private readonly Dictionary<int, KfxStyle> _styles = [];
    private int _elements;
    private long _textLeft;

    internal KfxPages(
        KfxContainer container,
        BookMetadata metadata,
        KfxFiles files,
        KindleOptions options,
        CancellationToken cancellationToken
    )
    {
        (_files, _options, _textLeft) = (files, options, options.MaxTextBytes);
        (_title, Language) = (metadata.Title ?? "Untitled", metadata.Languages is [var language, ..] ? language : null);
        Tree = new KfxTree(container);
        _sections = ReadOrder(container);
        if (_sections.Length == 0)
            throw PalmDatabase.Damaged("it has no text");
        Sections =
        [
            .. Enumerable
                .Range(1, _sections.Length)
                .Select(i => new BookSection(
                    string.Create(CultureInfo.InvariantCulture, $"text/part{i:0000}.xhtml"),
                    MediaTypes.Xhtml
                )),
        ];
        for (int i = 0; i < _sections.Length; i++)
        {
            _byPath.Add(Sections[i].Path, i);
            Index(Tree.PageOf(_sections[i]), i, [], 0, cancellationToken);
        }

        foreach ((int name, IonValue value) in container.All(StylePart))
            _styles.Add(name, KfxStyle.Read(string.Create(CultureInfo.InvariantCulture, $"s{name}"), value));
        foreach ((int name, IonValue value) in container.All(Anchor))
        {
            if (value[Address].Text is { } address)
            {
                if (SafeAddress(address) is { } safe)
                    _links.Add(name, safe);
            }
            else if (Lead(value[Position]) is { } place)
            {
                _links.Add(name, place.Fragment is null ? NameOf(place.Path) : $"{NameOf(place.Path)}#{place.Fragment}");
            }
        }

        Navigation = ReadNavigation(container);
        Resources = [new BookResource(StylePath, MediaTypes.Css), .. files.Resources];
    }

    public IReadOnlyList<BookSection> Sections { get; }

    public IReadOnlyList<BookResource> Resources { get; }

    public IReadOnlyList<BookNavigationItem> Navigation { get; }

    internal KfxTree Tree { get; }

    internal string? Language { get; }

    public byte[]? Read(string path)
    {
        if (path == StylePath)
            return Encoding.UTF8.GetBytes(WriteStyles());
        if (!_byPath.TryGetValue(path, out int section))
            return _files.Read(path);
        var markup = new KfxMarkup(this, section, _options.MaxTextBytes);
        return Encoding.UTF8.GetBytes(
            PageShell.Write(_title, Language, $"../{StylePath}", markup.Write(Tree.PageOf(_sections[section])))
        );
    }

    internal KfxStyle? StyleOf(int? name) => name is { } one ? _styles.GetValueOrDefault(one) : null;

    internal string? LinkOf(int? anchor) => anchor is { } one ? _links.GetValueOrDefault(one) : null;

    internal string? PictureOf(int? resource) =>
        resource is { } one && _files.Find(one) is { } found && MediaTypes.IsImage(found.MediaType) ? $"../{found.Path}" : null;

    /// <summary>The places in the text of an element that links lead to, from 0 on, which is the element itself.</summary>
    /// <param name="element">The number of the element; where some have the same, links lead to the first of them.</param>
    /// <param name="section">The number of the section that is written.</param>
    internal IReadOnlySet<int>? TargetsIn(long element, int section) =>
        _targets.TryGetValue(element, out SortedSet<int>? places) && _places[element].Section == section ? places : null;

    internal static string FragmentOf(long element, int offset) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(element < 0 ? 'n' : 'e')}{Math.Abs(element)}{(offset > 0 ? $"-{offset}" : "")}"
        );

    internal static bool IsRightToLeft(KfxContainer container) =>
        container
            .All(DocumentData)
            .Concat(container.All(MetadataPart))
            .Any(one =>
                one.Value[Direction].Symbol == RightToLeft
                || one.Value[PageDirection].Symbol == RightToLeft
                || one.Value[BindingDirection].Symbol == BindingRight
            );

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private static string? SafeAddress(string address) =>
        address.Length <= MaxAddress
        && Uri.TryCreate(LooseXml.Clean(address), UriKind.Absolute, out Uri? uri)
        && uri.Scheme is "http" or "https" or "mailto" or "tel"
            ? uri.AbsoluteUri
            : null;

    private static int[] ReadOrder(KfxContainer container)
    {
        IonValue[] orders =
        [
            .. container
                .All(DocumentData)
                .Concat(container.All(MetadataPart))
                .SelectMany(one => one.Value[ReadingOrders].Items)
                .Where(order => order[KfxSymbols.Sections].Items.Any()),
        ];
        IEnumerable<int> names =
            orders.Length == 0
                ? container.All(Section).Select(one => one.Name)
                : orders
                    .Where(order => order[ReadingOrderName].Symbol == DefaultOrder)
                    .Concat(orders)
                    .First()[KfxSymbols.Sections]
                    .Items.Select(name => name.Symbol ?? -1);
        return [.. names.Distinct().Where(name => container.Find(Section, name).Kind != IonKind.None)];
    }

    // Finds out where each element is, and that the documents will not be longer than the limit.
    private void Index(
        IonValue element,
        int section,
        HashSet<(int Kind, int Name)> shown,
        int depth,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        KfxTree.CheckDepth(depth);
        CountElement();
        IonValue text = Tree.TextOf(element);
        IonValue[] children = [.. Tree.ChildrenOf(element, section, shown)];
        // Each element in a line counts as a letter.
        long length = Count(text) + children.Sum(child => child.Kind == IonKind.Text ? Count(child) : 1);
        if (KfxTree.IdOf(element) is { } id)
            _places.TryAdd(id, new Place(section, depth == 0, KfxTree.IsLine(text, children) ? length : 0));
        foreach (IonValue child in children.Where(child => child.Kind == IonKind.Struct))
            Index(child, section, shown, depth + 1, cancellationToken);

        void CountElement()
        {
            if (++_elements > MaxElements)
                throw new ImageLimitExceededException("The book has too many elements.");
        }

        long Count(IonValue part)
        {
            if (part.Text is not { } told)
                return 0;
            CountElement();
            _textLeft -= told.Length;
            if (_textLeft < 0)
                throw new ImageLimitExceededException("The text of the book is longer than the limit.");
            return KfxText.LengthOf(told);
        }
    }

    // Where a link leads to; the document will have the name of the place.
    private (string Path, string? Fragment)? Lead(IonValue position)
    {
        if (KfxTree.IdOf(position) is not { } id || !_places.TryGetValue(id, out Place? place))
            return null;
        string path = Sections[place.Section].Path;
        if (place.IsPage)
            return (path, null);
        int offset = position[Offset].Integer is { } told && told > 0 && told < place.Length ? (int)told : 0;
        if (!_targets.TryGetValue(id, out SortedSet<int>? targets))
            _targets.Add(id, targets = []);
        targets.Add(offset);
        return (path, FragmentOf(id, offset));
    }

    private List<BookNavigationItem> ReadNavigation(KfxContainer container)
    {
        var shown = new HashSet<(int Kind, int Name)>();
        IEnumerable<IonValue> containers = container
            .All(KfxSymbols.Navigation)
            .SelectMany(one => one.Value.Kind == IonKind.List ? one.Value.Items : [one.Value])
            .SelectMany(order => order[NavigationContainers].Items)
            .Select(one => Resolve(NavigationContainer, one));
        foreach (IonValue contents in containers)
        {
            if (contents[NavigationType].Symbol == Contents && ReadEntries(contents, 0) is { Count: > 0 } items)
                return items;
        }

        return [];

        IonValue Resolve(int kind, IonValue value) =>
            value.Symbol is not { } name ? value
            : shown.Add((kind, name)) ? container.Find(kind, name)
            : default;

        List<BookNavigationItem> ReadEntries(IonValue parent, int depth)
        {
            KfxTree.CheckDepth(depth);
            var items = new List<BookNavigationItem>();
            foreach (IonValue entry in parent[Entries].Items.Select(one => Resolve(NavigationUnit, one)))
            {
                if (entry.Kind != IonKind.Struct)
                    continue;
                string title = LooseXml.Clean(entry[Representation][Label].Text ?? "").Trim();
                (string Path, string? Fragment)? place = Lead(entry[TargetPosition]);
                items.Add(
                    new BookNavigationItem(PageShell.TitleOf(title), place?.Path, place?.Fragment, ReadEntries(entry, depth + 1))
                );
            }

            return items;
        }
    }

    private string WriteStyles()
    {
        var text = new StringBuilder(Reset).Append(_files.Styles);
        foreach (KfxStyle style in _styles.Values)
        {
            if (style.Css.Length > 0)
                text.Append(CultureInfo.InvariantCulture, $".{style.ClassName} {{ {style.Css} }}\n");
        }

        return text.ToString();
    }

    /// <param name="Section">The number of its section.</param>
    /// <param name="IsPage">Whether it is the page of the section itself.</param>
    /// <param name="Length">The letters of its line; 0 where it is none.</param>
    private sealed record Place(int Section, bool IsPage, long Length);
}
