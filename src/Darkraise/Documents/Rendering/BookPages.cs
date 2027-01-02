using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.IO;
using Darkraise.Layout;
using Darkraise.Layout.Paging;
using Darkraise.Layout.Painting;
using Darkraise.Text.Fonts;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Hyphenation;
using Darkraise.Web;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// The pages of one section of a book, usually a chapter: <see cref="BookRenderer.Open(int, CancellationToken)"/> makes them. Used by the thread that
/// made them.
/// </summary>
public sealed partial class BookPages : IDisposable
{
    // A page of a book has seldom more; the rest of a document with more has no names to go to.
    private const int MaxAnchors = 100_000;
    private const int MaxFonts = 64;
    private const int MaxLinkAreas = 200_000;
    private const double MinContent = 20;

    // More than the longer side of A0.
    private const double MaxAskedSide = 5_000;

    private readonly BookHost _host = new();
    private readonly BookPageOptions _options;
    private readonly BookFiles _files;
    private readonly string _path;
    private readonly WebPage _page;
    private readonly ShapedTextMeasurer _measurer;
    private readonly CancellationToken _cancellationToken;
    private readonly (double Width, double Height)? _fixedSize;
    private readonly PageStack _stack;
    private readonly DocumentLayout? _layout;
    private readonly IReadOnlyList<DisplayItem> _items = [];
    private readonly PageItems? _shown;
    private Dictionary<int, List<BookLink>>? _links;
    private Dictionary<string, float>? _anchors;
    private readonly Func<int, PlacedBox> _boxOf;
    private double _imageScale;
    private bool _isDisposed;

    internal BookPages(
        BookFiles files,
        BookSection section,
        BookPageOptions options,
        string? language,
        bool startsVerso,
        bool isRightToLeft,
        CancellationToken cancellationToken
    )
    {
        _files = files;
        _options = options;
        _path = section.Path;
        _cancellationToken = cancellationToken;
        _measurer = new ShapedTextMeasurer(options.Fonts, language, cancellationToken);
        string html = HtmlOf(files, section, options, out (double Width, double Height)? viewport, cancellationToken);
        _fixedSize = section.IsFixedLayout ? viewport ?? (options.Width, options.Height) : null;
        (double contentWidth, double contentHeight) = SizeOf(BoxOf(PageBox.None));
        _page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = _measurer,
                LineBreaker = UnicodeLineBreaker.Instance,
                ResourceLoader = files,
                RunsScripts = false,
                // The book gives its own to the measurer.
                LoadsFonts = false,
                Limits = new WebLimits { LayoutTimeout = options.SectionTimeout },
                Media = new CssMedia
                {
                    ViewportWidth = contentWidth,
                    ViewportHeight = contentHeight,
                    IsPrint = true,
                    CanHover = false,
                },
            },
            _host
        );
        try
        {
            _ = _page.LoadHtml(html, BookFiles.FolderOf(_path));
            _host.Run(cancellationToken);
            CascadeRuleSet? rules = _page.Styles?.KnownRules;
            AddFonts(rules?.FontFaces ?? []);
            PageRules? pageRules = _fixedSize is null && options.UsesPageRules ? rules?.Pages : null;
            StyleFlow flow = pageRules?.UsesFlow == true ? FlowOfRoot() : default;
            _stack = new PageStack(
                page =>
                {
                    (double width, double height) = SizeOf(_boxOf!(page));
                    return (float)(_stack!.Axis.IsVertical ? width : height);
                },
                startsVerso,
                isRightToLeft
            );
            _boxOf = page =>
                BoxOf(pageRules?.BoxOf(page == 0, _stack.IsLeft(page), flow, (options.Width, options.Height)) ?? PageBox.None);
            // All pages have the text laid out once, so as wide as the narrowest of the first, a left and a right one.
            contentHeight = SizeOf(_boxOf(0)).Height;
            contentWidth = Enumerable.Range(0, 3).Min(page => SizeOf(_boxOf(page)).Width);
            _page.SetViewport(contentWidth, contentHeight);
            Hyphenate(language);
            if (_page.Styles is { UsesVertical: true } && IsVertical())
                _page.SetViewport(contentWidth, Enumerable.Range(0, 3).Min(page => SizeOf(_boxOf(page)).Height));
            if (_page.Paginate(_stack) is { } laidOut)
            {
                _layout = laidOut.Layout;
                DisplayList list = laidOut.Items;
                // The size of a background's picture is asked for when it is first painted.
                if (_page.Images is { IsDecoding: true })
                {
                    _host.Run(cancellationToken);
                    list = _page.PaintPages(_layout) ?? list;
                }

                _items = list.Items;
                IsComplete =
                    list.Cut == DisplayListCut.None
                    && _layout.Issues.Count == 0
                    && !_stack.IsFull
                    && !_page.HasStopped
                    && !files.HasRefused;
                _shown = new PageItems(
                    _items,
                    [.. Enumerable.Range(0, Count + 1).Select(page => page == 0 ? 0 : StripOf(page - 1).Bottom)],
                    _fixedSize is not null,
                    run => _measurer.GetMetrics(run.Font).Ascent,
                    cancellationToken,
                    _stack.Axis
                );
                IsComplete &= _shown.IsComplete;
            }
        }
        catch
        {
            _page.Dispose();
            throw;
        }
    }

    // A page and the part of it that has the text.
    private readonly record struct PlacedBox(double Width, double Height, double Top, double Right, double Bottom, double Left);

    /// <summary>How many pages the section has, at least one.</summary>
    public int Count => _fixedSize is null ? _stack.Count : 1;

    /// <summary>
    /// Whether all of the section is on the pages; false when it passed a limit or took too long, or when a page that was drawn
    /// has a picture that is too large.
    /// </summary>
    public bool IsComplete { get; private set; }

    /// <summary>Gets how large a page is, in CSS pixels.</summary>
    /// <param name="page">The page, from 0.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such page.</exception>
    public (double Width, double Height) GetSize(int page)
    {
        PlacedBox box = _boxOf(Checked(page));
        return (box.Width, box.Height);
    }

    /// <summary>Draws a page on a canvas, whose units are CSS pixels, with the page's corner where its origin is.</summary>
    /// <param name="page">The page, from 0.</param>
    /// <param name="canvas">The canvas. The page's own paper is not painted.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such page.</exception>
    public void Draw(int page, Canvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        double scale = Math.Sqrt(Math.Abs(canvas.Matrix.Determinant));
        Draw(Checked(page), new CanvasSurface(canvas, _cancellationToken), Math.Clamp(scale, 0.1, 16));
    }

    /// <summary>Makes a picture of a page on white paper.</summary>
    /// <param name="page">The page, from 0.</param>
    /// <param name="scale">How many pixels a CSS pixel becomes.</param>
    /// <returns>The picture, opaque.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is no such page, or the scale is not from 0.01 to 20.</exception>
    /// <exception cref="LimitExceededException">What is drawn together needs too much memory at this scale.</exception>
    public PixelBuffer Render(int page, double scale = 1)
    {
        if (!(scale is >= 0.01 and <= 20))
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The scale is from 0.01 to 20.");
        (double width, double height) = GetSize(page);
        PixelBuffer picture = PixelBuffer.Allocate(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)),
            SvgDocument.PixelFormat
        );
        try
        {
            var canvas = new Canvas(picture, cancellationToken: _cancellationToken);
            canvas.Fill(
                GraphicsPath.Rectangle(new RectD(0, 0, picture.Width, picture.Height)),
                new SolidPaint(System.Numerics.Vector4.One)
            );
            canvas.Transform(Matrix3x2D.Scale(scale, scale));
            Draw(page, canvas);
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    /// <summary>Finds the page a named place is on.</summary>
    /// <param name="fragment">The name, which is an <c>id</c> of the section.</param>
    /// <returns>The page, from 0; null when nothing has the name.</returns>
    public int? FindPage(string fragment)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        return Find(fragment)?.Page;
    }

    /// <summary>Gets the links of a page.</summary>
    /// <param name="page">The page, from 0.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such page.</exception>
    public IReadOnlyList<BookLink> GetLinks(int page)
    {
        Checked(page);
        _links ??= FindLinks();
        return _links.TryGetValue(page, out List<BookLink>? links) ? links : [];
    }

    /// <summary>Frees the section. Pages that were drawn stay.</summary>
    public void Dispose()
    {
        _isDisposed = true;
        _page.Dispose();
    }

    internal void Draw(int page, PageSurface surface, double scale)
    {
        PlacedBox box = _boxOf(page);
        (float top, float bottom) = StripOf(page);
        double fit = ScaleOf(box);
        // What sticks out at the sides shows in the margins.
        bool isVertical = _stack.Axis.IsVertical;
        DisplayRect part = isVertical
            ? _stack.Axis.RectOf(top, bottom, (float)(-box.Top / fit), (float)(box.Height / fit))
            : _stack.Axis.RectOf(top, bottom, (float)(-box.Left / fit), (float)(box.Width / fit));
        if (_shown is null)
            return;
        ReadPictures(_shown.Of(page), surface, scale * fit);
        surface.Save();
        surface.Transform(new Matrix3x2D(fit, 0, 0, fit, isVertical ? box.Left : 0, isVertical ? 0 : box.Top));
        IsComplete &= PagePainter.Paint(
            _shown,
            page,
            part,
            _fixedSize is not null,
            surface,
            _measurer,
            _page.Images,
            (float)(scale * fit),
            _cancellationToken
        );
        surface.Restore();
    }

    /// <summary>The names of the section and where each is.</summary>
    internal IEnumerable<(string Name, (int Page, double? Top) Place)> Anchors
    {
        get
        {
            if (_anchors is null)
                FindAnchors();
            return _anchors!.Keys.Select(name => (name, Find(name)!.Value));
        }
    }

    /// <summary>The pieces of text in the order they are drawn in, for tests.</summary>
    internal IEnumerable<string> TextRuns => _items.OfType<TextRunItem>().Select(run => run.Text);

    /// <summary>
    /// The page a name is on, and how far down in CSS pixels; null on a page of vertical lines, all of which begin at its top.
    /// </summary>
    internal (int Page, double? Top)? Find(string fragment)
    {
        if (_anchors is null)
            FindAnchors();
        if (!_anchors!.TryGetValue(fragment, out float place))
            return null;
        if (_fixedSize is not null)
            return (0, 0);
        int page = PageOf(place);
        return (page, _stack.Axis.IsVertical ? null : Math.Max(0, _boxOf(page).Top + place - _stack.TopOf(page)));
    }

    // A page box has the direction of the root, and not that of the body, as in Chrome.
    private StyleFlow FlowOfRoot() =>
        _page is { Document.DocumentElement: { } root, Styles: { } styles } ? styles.GetComputedStyle(root).Flow : default;

    private int Checked(int page) =>
        page >= 0 && page < Count ? page : throw new ArgumentOutOfRangeException(nameof(page), page, "There is no such page.");

    private (float Top, float Bottom) StripOf(int page) =>
        _fixedSize is { } size
            ? (0, (float)(_stack.Axis.IsVertical ? size.Width : size.Height))
            : (_stack.TopOf(page), _stack.TopOf(page + 1));

    // A page of a fixed layout is made as large as the paper lets it be.
    private double ScaleOf(PlacedBox box) => _fixedSize is { } size ? (box.Width - 2 * box.Left) / size.Width : 1;

    private (double Width, double Height) SizeOf(PlacedBox box) =>
        _fixedSize ?? (box.Width - box.Left - box.Right, box.Height - box.Top - box.Bottom);

    private PlacedBox BoxOf(PageBox rules)
    {
        // A book may not ask for sheets that nobody could draw.
        (double width, double height) = rules.Size is { } asked
            ? (Math.Min(asked.Width, MaxAskedSide), Math.Min(asked.Height, MaxAskedSide))
            : (_options.Width, _options.Height);
        width = Math.Clamp(width, 50, BookPageOptions.MaxSide);
        height = Math.Clamp(height, 50, BookPageOptions.MaxSide);
        if (_fixedSize is { } size)
        {
            double fit = Math.Min(width / size.Width, height / size.Height),
                left = (width - size.Width * fit) / 2,
                top = (height - size.Height * fit) / 2;
            return new PlacedBox(width, height, top, left, top, left);
        }

        double Side(int side, double of) => Math.Clamp(rules.Margins[side] ?? _options.Margin, 0, (of - MinContent) / 2);
        return new PlacedBox(width, height, Side(0, height), Side(1, width), Side(2, height), Side(3, width));
    }

    /// <summary>Writes a section as the HTML its pages are laid out from, whose references are relative to the section's file.</summary>
    internal static string HtmlOf(
        BookFiles files,
        BookSection section,
        BookPageOptions options,
        out (double Width, double Height)? viewport,
        CancellationToken cancellationToken
    )
    {
        const string Pictures = "body { margin: 0 } img, svg, video { max-width: 100%; max-height: 100vh }";
        string css = string.Create(
            CultureInfo.InvariantCulture,
            $"html {{ font-size: {options.FontSize}px; font-family: {FamilyOf(options.FontFamily)} }} {(section.IsFixedLayout ? "body { margin: 0 }" : Pictures)}"
        );
        if (section.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            viewport = null;
            string address = "./" + Uri.EscapeDataString(section.Path[(section.Path.LastIndexOf('/') + 1)..]);
            if (
                section.MediaType.StartsWith("image/svg", StringComparison.OrdinalIgnoreCase)
                && files.Read(section.Path) is { } svg
            )
                address =
                    SvgPictures
                        .AddressOf(XmlText.Decode(svg), SectionHtml.Namespace, ReadReference, cancellationToken)
                        ?.Replace("&", "&amp;", StringComparison.Ordinal)
                        .Replace("\"", "&quot;", StringComparison.Ordinal)
                    ?? address;
            return $"<!DOCTYPE html><style>{css} img {{ display: block; width: 100%; height: 100vh; object-fit: contain }}</style><img src=\"{address}\">";
        }

        byte[] bytes =
            files.Read(section.Path)
            ?? throw (
                files.HasRefused
                    ? new LimitExceededException($"The file '{section.Path}' is over the limits the book was opened with.")
                    : new MalformedFileException($"The book has no file '{section.Path}'.")
            );
        return SectionHtml.Write(XmlText.Decode(bytes), css, options.Css ?? "", ReadReference, out viewport, cancellationToken);

        byte[]? ReadReference(string href)
        {
            WebReference reference = WebReference.Resolve(href, BookFiles.FolderOf(section.Path));
            return reference.Kind == WebReferenceKind.Local && BookFiles.PathOf(reference.Location) is { } path
                ? files.Read(path)
                : null;
        }
    }

    private static string FamilyOf(string family) =>
        family is "serif" or "sans-serif" or "monospace" or "cursive" or "fantasy" or "system-ui"
            ? family
            : $"\"{family.Replace("\\", "", StringComparison.Ordinal).Replace("\"", "", StringComparison.Ordinal)}\"";

    private void AddFonts(IReadOnlyList<CssFontFace> faces)
    {
        int read = 0;
        foreach (CssFontFace face in faces)
        {
            string? family = null;
            (int lightest, int heaviest) = (400, 400);
            bool isItalic = false;
            CssValue? source = null;
            foreach ((string name, CssValue value) in face.Descriptors)
                switch (name)
                {
                    case "font-family":
                        family = (value as CssString)?.Text;
                        break;
                    case "font-weight":
                        (lightest, heaviest) = value is CssValueList { Items: [var from, var to] }
                            ? (WeightOf(from), WeightOf(to))
                            : (WeightOf(value), WeightOf(value));
                        break;
                    case "font-style":
                        isItalic = value is not CssKeyword { Name: "normal" };
                        break;
                    case "src":
                        source = value;
                        break;
                }

            if (family is null || source is null)
                continue;
            string folder = face.Source is { } sheet ? Path.GetDirectoryName(sheet) ?? BookFiles.Root : BookFiles.FolderOf(_path);
            foreach (string address in Addresses(source))
            {
                if (++read > MaxFonts)
                    return;
                if (LoadFont(address, folder) is not { } font)
                    continue;
                _measurer.AddFont(family, Math.Min(lightest, heaviest), Math.Max(lightest, heaviest), isItalic, font);
                break;
            }
        }

        static int WeightOf(CssValue value) =>
            value switch
            {
                CssKeyword { Name: "bold" } => 700,
                CssNumeric number when number.IsLiteral(out double weight, out _) => (int)Math.Clamp(weight, 1, 1000),
                _ => 400,
            };
    }

    // Where the style sheets let words be parted, they get soft hyphens, which the layout knows.
    private void Hyphenate(string? language)
    {
        if (_page.Document?.DocumentElement is not { } root || _page.Styles is not { } styles)
            return;
        var found = new List<(HtmlTextNode Text, string Parted)>();
        var pending = new Stack<(HtmlNode Node, Hyphenator? Hyphenator)>();
        pending.Push((root, Hyphenator.For(language)));
        while (pending.TryPop(out (HtmlNode Node, Hyphenator? Hyphenator) at))
        {
            Hyphenator? hyphenator = at.Hyphenator;
            if (at.Node is HtmlElement element)
            {
                if (element.GetAttributeValue("lang") is { } own)
                    hyphenator = Hyphenator.For(own);
                bool isParted = hyphenator is not null && styles.GetComputedStyle(element).Keyword(BoxStyles.Hyphens) == "auto";
                if (element.LocalName is "style" or "script" or "title" or "textarea" or "svg" or "math")
                    continue;
                foreach (HtmlNode child in element.ChildNodes)
                    if (child is not HtmlTextNode text)
                        pending.Push((child, hyphenator));
                    else if (isParted && hyphenator!.Hyphenate(text.Text) is var parted && !ReferenceEquals(parted, text.Text))
                        found.Add((text, parted));
            }
        }

        foreach ((HtmlTextNode text, string parted) in found)
            text.Text = parted;
    }

    private FontFace? LoadFont(string address, string folder)
    {
        WebReference reference = WebReference.Resolve(address, folder);
        if (!reference.IsLoadable || _files.Load(reference.Location, 64 << 20, _cancellationToken) is not { IsLoaded: true } file)
            return null;
        try
        {
            return FontFile.Read(file.Content, cancellationToken: _cancellationToken).Faces is [{ } face, ..] ? face : null;
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    private static IEnumerable<string> Addresses(CssValue value) =>
        value switch
        {
            CssUrl url => [url.Address],
            CssValueList list => list.Items.SelectMany(Addresses),
            _ => [],
        };

    // The pictures of a page are read when it is drawn, so that a book of many has only those of one page in memory.
    private void ReadPictures(IReadOnlyList<DisplayItem> items, PageSurface surface, double scale)
    {
        if (_page.Images is not { } images)
            return;
        List<DisplayItem> shown =
        [
            .. items.Where(item =>
                item is PopItem
                || PageItems.IsGroup(item)
                || (
                    item is ImageItem image
                    && (
                        image.RepeatX
                        || image.RepeatY
                        || images.LocationOf(image) is not { } location
                        || !surface.HasFile(location)
                    )
                )
            ),
        ];
        _imageScale = Math.Max(_imageScale, scale);
        images.Paint(shown, _imageScale);
        _host.Run(_cancellationToken);
    }

    private Dictionary<int, List<BookLink>> FindLinks()
    {
        var found = new Dictionary<int, List<BookLink>>();
        if (_layout is not { } layout || _page.Document?.DocumentElement is not { } root)
            return found;
        PageAxis axis = _stack.Axis;
        int left = MaxLinkAreas;
        foreach (HtmlElement element in root.DescendantElements())
        {
            if (element.LocalName is not ("a" or "area") || element.GetAttributeValue("href") is not { Length: > 0 } href)
                continue;
            _cancellationToken.ThrowIfCancellationRequested();
            if (Resolve(href) is not { } link)
                continue;
            foreach (DisplayRect part in layout.PartsOf(element).Select(part => DisplayRect.Of(layout.Placed(element, part))))
            {
                (float first, float last) = axis.SpanOf(part);
                (float length, float height) = axis.IsVertical ? (part.Height, part.Width) : (part.Width, part.Height);
                if (!(length > 0 && last > 0))
                    continue;
                for (int page = PageOf(first); page <= PageOf(last); page++)
                {
                    (float top, float bottom) = StripOf(page);
                    float from = Math.Max(first, top),
                        to = Math.Min(last, bottom);
                    if (!(to - from > Math.Min(PagePainter.Hair, height / 2)))
                        continue;
                    if (--left < 0)
                        return found;
                    PlacedBox box = _boxOf(page);
                    double scale = ScaleOf(box);
                    if (!found.TryGetValue(page, out List<BookLink>? links))
                        found[page] = links = [];
                    float along = axis.Mode == WritingMode.VerticalRl ? bottom - to : from - top;
                    DisplayRect area = axis.IsVertical
                        ? new DisplayRect(along, part.Y, to - from, length)
                        : new DisplayRect(part.X, along, length, to - from);
                    links.Add(
                        link with
                        {
                            Area = new RectD(
                                box.Left + area.X * scale,
                                box.Top + area.Y * scale,
                                area.Width * scale,
                                area.Height * scale
                            ),
                        }
                    );
                }
            }
        }

        return found;
    }

    private int PageOf(float y) => _fixedSize is null ? Math.Min(_stack.PageAt(Math.Max(0, y)), Count - 1) : 0;

    private void FindAnchors()
    {
        _anchors = new Dictionary<string, float>(StringComparer.Ordinal);
        if (_layout is not { } layout || _page.Document?.DocumentElement is not { } root)
            return;
        // A name on something without a place, as an empty anchor may be, is where the next thing is.
        var waiting = new List<string>();
        foreach (HtmlElement element in root.DescendantElements().Prepend(root))
        {
            if (_anchors.Count + waiting.Count >= MaxAnchors)
                break;
            string? id = element.GetAttributeValue("id"),
                name = element.LocalName == "a" ? element.GetAttributeValue("name") : null;
            if (!string.IsNullOrEmpty(id))
                waiting.Add(id);
            if (!string.IsNullOrEmpty(name))
                waiting.Add(name);
            if (
                waiting.Count == 0
                || layout.PartsOf(element).Select(part => (float?)PlaceOf(layout.Placed(element, part))).FirstOrDefault()
                    is not { } place
            )
                continue;
            foreach (string found in waiting)
                _anchors.TryAdd(found, place);
            waiting.Clear();
        }

        foreach (string last in waiting)
            _anchors.TryAdd(last, _stack.TopOf(Count - 1));
    }

    // An inline element may be taller than its line, and so begin a hair above the page it is on.
    private float PlaceOf(LayoutRect part)
    {
        (float from, _) = _stack.Axis.SpanOf(DisplayRect.Of(part));
        return (_stack.Axis.IsVertical ? part.Width : part.Height) > 2 * PagePainter.Hair && _fixedSize is null
            ? Math.Max(from, _stack.TopOf(_stack.PageAt(Math.Max(0, from + PagePainter.Hair))))
            : from;
    }

    private BookLink? Resolve(string href)
    {
        href = href.Trim();
        int hash = href.IndexOf('#');
        string? fragment = hash >= 0 && hash + 1 < href.Length ? Uri.UnescapeDataString(href[(hash + 1)..]) : null;
        if (hash == 0)
            return new BookLink(default(RectD)) { Path = _path, Fragment = fragment };
        if (Uri.TryCreate(href, UriKind.Absolute, out Uri? absolute) && !absolute.IsFile)
            return absolute.Scheme is "http" or "https" or "mailto" or "tel" or "ftp"
                ? new BookLink(default(RectD)) { Address = absolute.AbsoluteUri }
                : null;
        WebReference reference = WebReference.Resolve(href, BookFiles.FolderOf(_path));
        return reference.Kind == WebReferenceKind.Local && BookFiles.PathOf(reference.Location) is { } path
            ? new BookLink(default(RectD)) { Path = path, Fragment = fragment }
            : null;
    }
}
