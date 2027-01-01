using System.Globalization;
using System.Net;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Documents.Djvu;

/// <summary>
/// A DjVu document as a book: each page is a document of a fixed size with the picture of the page, its text over it, which is
/// not seen but can be searched and marked, and its links. An instance is used by one thread at a time.
/// </summary>
public sealed class DjvuBook : IBook
{
    private const int MaxPixels = 1 << 26;

    // More are no text that anybody reads. What comes after them is there without a place.
    private const int MaxWords = 1 << 16;

    private static readonly CodecRegistry s_codecs = CodecRegistry.CreateDefault();

    private readonly DjvuDocument _document;
    private readonly DjvuBookOptions _options;
    private readonly Dictionary<string, (int Page, bool IsPicture)> _byPath = new(StringComparer.Ordinal);

    /// <summary>Makes a book of a document, which closes the document when it is disposed.</summary>
    /// <param name="document">The document.</param>
    /// <param name="options">How its pages become pictures; null for <see cref="DjvuBookOptions.Default"/>.</param>
    /// <param name="title">The title of a document that does not say one.</param>
    /// <param name="cancellationToken">Ends the reading of the document.</param>
    /// <exception cref="FileFormatException">The document is damaged, or a file of it is not there.</exception>
    /// <exception cref="IOException">The document cannot be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public DjvuBook(
        DjvuDocument document,
        DjvuBookOptions? options = null,
        string? title = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _options = options ?? DjvuBookOptions.Default;
        Metadata = ReadMetadata(document.GetMetadata(cancellationToken), title);
        var sections = new BookSection[document.Pages.Count];
        var resources = new List<BookResource>(sections.Length * 2);
        for (int i = 0; i < sections.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sections[i] = new BookSection(DocumentOf(i), "application/xhtml+xml") { IsFixedLayout = true };
            bool isInk = IsInk(document.Pages[i]);
            string picture = PictureOf(i, isInk);
            resources.Add(new BookResource(sections[i].Path, sections[i].MediaType));
            resources.Add(new BookResource(picture, isInk ? "image/png" : "image/jpeg"));
            _byPath.Add(sections[i].Path, (i, false));
            _byPath.Add(picture, (i, true));
        }

        (Sections, Resources) = (sections, resources);
        Navigation = [.. document.GetOutline(cancellationToken).Select(ToNavigation)];
        CoverPath = resources.Count > 1 ? resources[1].Path : null;
    }

    /// <inheritdoc/>
    public BookMetadata Metadata { get; }

    /// <summary>The pages as documents, each with its picture and of its size.</summary>
    public IReadOnlyList<BookSection> Sections { get; }

    /// <inheritdoc/>
    public IReadOnlyList<BookResource> Resources { get; }

    /// <summary>The contents of the document; an entry that leads out of it has no path.</summary>
    public IReadOnlyList<BookNavigationItem> Navigation { get; }

    /// <summary>The picture of the first page; null when the document has no pages.</summary>
    public string? CoverPath { get; }

    /// <summary>Opens a document as a book.</summary>
    /// <param name="path">Its file, whose name is the title of a document that does not say one.</param>
    /// <param name="options">How its pages become pictures; null for <see cref="DjvuBookOptions.Default"/>.</param>
    /// <param name="documentOptions">The limits; null for <see cref="DjvuOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="FileFormatException">The file is no DjVu document that can be read.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static DjvuBook Open(
        string path,
        DjvuBookOptions? options = null,
        DjvuOptions? documentOptions = null,
        CancellationToken cancellationToken = default
    )
    {
        DjvuDocument document = DjvuDocument.Open(path, documentOptions, cancellationToken);
        try
        {
            return new DjvuBook(document, options, Path.GetFileNameWithoutExtension(path), cancellationToken);
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public byte[] ReadResource(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!_byPath.TryGetValue(path, out (int Page, bool IsPicture) one))
            throw new MalformedFileException($"The document has no file \"{path}\".");
        return one.IsPicture ? Draw(one.Page) : Encoding.UTF8.GetBytes(WriteDocument(one.Page));
    }

    /// <summary>Closes the document.</summary>
    public void Dispose() => _document.Dispose();

    private static BookMetadata ReadMetadata(IReadOnlyDictionary<string, string> all, string? title)
    {
        string? author = Find("author"),
            isbn = Find("isbn");
        return new BookMetadata
        {
            Title = Find("title") ?? title,
            Contributors = author is null ? [] : [new BookContributor(author)],
            Languages = Find("language") is { } language ? [language] : [],
            Identifiers = isbn is null ? [] : [new BookIdentifier(isbn, "ISBN")],
            Subjects = Find("keywords") is { } words
                ? words.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                : [],
            Description = Find("subject"),
            Publisher = Find("publisher"),
            Published = Find("year"),
        };

        string? Find(string name) => all.GetValueOrDefault(name)?.Trim() is { Length: > 0 } text ? text : null;
    }

    private static string DocumentOf(int page) =>
        string.Create(CultureInfo.InvariantCulture, $"pages/page-{page + 1:0000}.xhtml");

    private static string PictureOf(int page, bool isInk) =>
        string.Create(CultureInfo.InvariantCulture, $"images/page-{page + 1:0000}.{(isInk ? "png" : "jpg")}");

    // Black ink on white paper is small as PNG, and JPEG would blur it.
    private static bool IsInk(DjvuPage page)
    {
        try
        {
            // What pages share are shapes and notes, which tell nothing.
            return page.GetOwnParts()
                .TrueForAll(part =>
                    part.Name is not ("BG44" or "BM44" or "PM44" or "BGjp" or "BG2k" or "FG44" or "FGjp" or "FG2k" or "FGbz")
                );
        }
        catch (FileFormatException)
        {
            // Whoever reads the page finds out.
            return false;
        }
    }

    private static BookNavigationItem ToNavigation(DjvuOutlineItem item) =>
        new(item.Title, item.PageIndex is { } page ? DocumentOf(page) : null, null, [.. item.Children.Select(ToNavigation)]);

    private double ScaleOf(DjvuPage page)
    {
        double scale = Math.Min(1, (double)_options.MaxDpi / page.Dpi);
        // A page can say that it is huge and have nothing on it.
        return Math.Min(scale, Math.Sqrt(MaxPixels / ((double)page.Width * page.Height)));
    }

    private byte[] Draw(int index)
    {
        DjvuPage page = _document.Pages[index];
        bool isInk = IsInk(page);
        using PixelBuffer picture = page.Render(new DjvuRenderOptions { Scale = ScaleOf(page) });
        using var output = new MemoryStream();
        s_codecs.Encode(
            isInk ? "png" : "jpeg",
            [new EncodeFrame(picture)],
            output,
            isInk ? new EncoderOptions() : new JpegEncoderOptions { Quality = _options.JpegQuality }
        );
        return output.ToArray();
    }

    private string WriteDocument(int index)
    {
        DjvuPage page = _document.Pages[index];
        double scale = ScaleOf(page);
        // As the page is drawn.
        int width = (int)Math.Max(Math.Round(page.Width * scale), 1),
            height = (int)Math.Max(Math.Round(page.Height * scale), 1);
        var html = new StringBuilder();
        html.Append(
            CultureInfo.InvariantCulture,
            $$"""
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE html>
            <html xmlns="http://www.w3.org/1999/xhtml">
              <head>
                <title>{{index + 1}}</title>
                <meta name="viewport" content="width={{width}}, height={{height}}"/>
                <style>
                  body { margin: 0; }
                  img { display: block; width: {{width}}px; height: {{height}}px; }
                  div { position: absolute; left: 0; top: 0; width: {{width}}px; height: {{height}}px; overflow: hidden;
                    color: transparent; font-size: 1px; line-height: 1; white-space: pre; }
                  span, a { position: absolute; }
                </style>
              </head>
              <body><img src="../{{PictureOf(index, IsInk(page))}}" alt=""/><div>
            """
        );
        AppendText(html, page.GetText(), scale);
        html.Append("</div>");
        foreach (DjvuLink link in page.GetLinks())
        {
            string? target =
                link.PageIndex is { } other ? DocumentOf(other)["pages/".Length..]
                : Uri.TryCreate(link.Target, UriKind.Absolute, out Uri? address)
                && address.Scheme is "http" or "https" or "mailto"
                    ? address.AbsoluteUri
                : null;
            if (target is null)
                continue;
            html.Append("<a href=\"").Append(Escape(target)).Append('"');
            if (link.Description.Length > 0)
                html.Append(" title=\"").Append(Escape(link.Description)).Append('"');
            AppendPlace(html, link.Bounds, scale);
            html.Append("></a>");
        }

        return html.Append("</body>\n</html>\n").ToString();
    }

    // Each letter once, whatever the places say, with the first word that has it.
    private static void AppendText(StringBuilder html, DjvuPageText text, double scale)
    {
        List<DjvuTextZone> words = [];
        if (text.Root is { } root)
            Collect(root);
        int at = 0,
            read = 0;
        // Some files list the words in another order than the text has them.
        foreach (DjvuTextZone word in words.OrderBy(word => word.Start))
        {
            int start = Math.Max(word.Start, read),
                end = word.Start + word.Length;
            if (end <= start)
                continue;
            read = end;
            int length = text.Text.AsSpan(start, end - start).TrimEnd().Length;
            if (length == 0)
                continue;
            html.Append(Escape(text.Text[at..start])).Append("<span");
            string letters = text.Text.Substring(start, length);
            AppendPlace(html, word.Bounds, scale, FindSize(word, letters));
            html.Append('>').Append(Escape(letters)).Append("</span>");
            at = start + length;
        }

        html.Append(Escape(text.Text[at..]));

        void Collect(DjvuTextZone zone)
        {
            if (zone.Kind < DjvuTextZoneKind.Word && zone.Children.Count > 0)
            {
                foreach (DjvuTextZone child in zone.Children)
                    Collect(child);
            }
            else if (words.Count < MaxWords)
            {
                words.Add(zone);
            }
        }
    }

    // How high the letters of a piece of text are.
    private static double FindSize(DjvuTextZone zone, string letters)
    {
        double height = zone.Bounds.Height,
            width = zone.Bounds.Width;
        if (zone.Kind >= DjvuTextZoneKind.Line)
        {
            // Words that stand on their side are as high as they are wide. One or two letters may well be narrow.
            return letters.Length > 2 && height > 2 * width ? width : height;
        }

        string[] lines = letters.Split('\n');
        // Letters are about half as wide as they are high.
        return Math.Min(height / lines.Length, 2 * width / lines.Max(line => line.Length));
    }

    private static void AppendPlace(StringBuilder html, RectI place, double scale, double? size = null)
    {
        html.Append(
            CultureInfo.InvariantCulture,
            $" style=\"left: {place.X * scale:0.#}px; top: {place.Y * scale:0.#}px; width: {place.Width * scale:0.#}px; "
        );
        html.Append(
            CultureInfo.InvariantCulture,
            $"{(size is null ? "height" : "font-size")}: {Math.Max((size ?? place.Height) * scale, 1):0.#}px\""
        );
    }

    private static string Escape(string text) => WebUtility.HtmlEncode(LooseXml.Clean(text));
}
