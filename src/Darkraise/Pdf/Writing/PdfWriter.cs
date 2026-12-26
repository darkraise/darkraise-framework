// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/edit/cpdf_creator.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, the order of a file's parts, in C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Navigation;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Security;
using Darkraise.Text.Fonts;

namespace Darkraise.Pdf.Writing;

/// <summary>Writes a PDF file, or adds to one that is there.</summary>
/// <remarks>
/// Pages, pictures and attachments go to the stream as they are done, and <see cref="Finish"/> writes the rest, such as the
/// fonts with the glyphs that were used. The same calls with the same options give the same bytes, unless the file is
/// encrypted. A writer is used by one thread at a time.
/// </remarks>
public sealed class PdfWriter : IDisposable
{
    // Beyond it programs refuse a page, as ISO 32000-1, annex C says.
    private const double LargestPage = 14_400;

    private readonly PdfFile? _source;
    private readonly PdfReference _pageTree;
    private readonly List<(PdfReference Reference, Matrix3x2D ToPage)> _pages = [];
    private readonly List<PdfReference> _added = [];
    private readonly List<PdfPageWriter> _open = [];
    private readonly List<Action> _atEnd = [];
    private readonly List<(PdfString Name, PdfObject File)> _attachments = [];
    private readonly Dictionary<FontInstance, FontWriter> _fonts = [];
    private readonly Dictionary<PageLook, PdfReference> _looks = [];
    private readonly ConditionalWeakTable<Paint, PdfReference> _pictures = [];
    private readonly ConditionalWeakTable<Paint, PdfReference> _colors = [];
    private readonly ConditionalWeakTable<Paint, PdfReference> _alphas = [];
    private readonly HashSet<int> _changed = [];
    private readonly PdfDictionary _trailer;

    /// <summary>Starts a new file.</summary>
    /// <param name="output">Where it is written to. It stays open.</param>
    /// <param name="options">What the file says of itself, and how it is packed.</param>
    /// <param name="cancellationToken">Stops the writing at any of the calls.</param>
    public PdfWriter(Stream output, PdfWriterOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        (Options, CancellationToken) = (options ?? new PdfWriterOptions(), cancellationToken);
        PdfDictionary? encryption = null;
        PdfSecurity? security = Options.Encryption is { } wanted ? PdfSecurity.Create(wanted, out encryption) : null;
        File = new PdfFileWriter(output, Options.UsesObjectStreams, Options.Compression, security);
        _trailer = Values.Dictionary(("Encrypt", encryption is null ? null : File.AddPlain(encryption)));
        _pageTree = File.Reserve();
    }

    private PdfWriter(PdfDocument document, Stream output, PdfWriterOptions options, CancellationToken cancellationToken)
    {
        (Options, CancellationToken, _source) = (options, cancellationToken, document.File);
        foreach (PdfPage page in document.Pages)
            _pages.Add((new PdfReference(_source, page.Number, 0), page.ToView.Invert()));
        File = new PdfFileWriter(output, _source, options.Compression, cancellationToken);
        PdfDictionary trailer = _source.Trailer;
        _trailer = Values.Dictionary(
            ("Root", trailer.GetWritten("Root")),
            ("Info", trailer.GetWritten("Info")),
            ("Encrypt", trailer.GetWritten("Encrypt"))
        );
        // A page may stand in the place of the tree, which then needs a tree around it.
        _pageTree =
            _source.Root.GetWritten("Pages") is PdfReference tree
            && tree.Resolved is PdfDictionary pages
            && pages.GetArray("Kids") is not null
                ? tree
                : File.Reserve();
    }

    /// <summary>The bookmarks of the file, which are written after those a file already has.</summary>
    public IList<PdfBookmark> Bookmarks { get; } = [];

    /// <summary>How many pages the file has so far.</summary>
    public int PageCount => _pages.Count;

    internal PdfWriterOptions Options { get; }

    internal CancellationToken CancellationToken { get; }

    internal PdfFileWriter File { get; }

    internal PdfReference PageTree => _pageTree;

    internal bool IsAddition => _source is not null;

    internal bool IsFinished { get; private set; }

    /// <summary>
    /// Adds to a file: its own bytes are written as they are, and what is new after them, so that signatures stay valid for
    /// what they signed. A damaged file is written anew, with the objects that were found.
    /// </summary>
    /// <param name="document">The file, which stays open at least until <see cref="Finish"/>.</param>
    /// <param name="output">Where the whole file is written to; never the file itself. It stays open.</param>
    /// <param name="options">What the file says of itself from now on: what is not set stays as it is.</param>
    /// <param name="cancellationToken">Stops the writing at any of the calls.</param>
    /// <exception cref="ArgumentException">The options name an encryption, which only new files get.</exception>
    /// <exception cref="PdfPasswordException">The file's attachments are encrypted, and it was opened without the password.</exception>
    /// <exception cref="FileFormatException">The file is too damaged to be written.</exception>
    public static PdfWriter Append(
        PdfDocument document,
        Stream output,
        PdfWriterOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);
        options ??= new PdfWriterOptions();
        if (options.Encryption is not null)
            throw new ArgumentException("A file that is added to keeps its own encryption.", nameof(options));
        return new PdfWriter(document, output, options, cancellationToken);
    }

    /// <summary>Adds a page behind the others.</summary>
    /// <param name="width">Its width, in points of 1/72 inch: 595.28 for A4.</param>
    /// <param name="height">Its height: 841.89 for A4.</param>
    /// <returns>What draws on the page.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A side is not from 3 to 14,400 points.</exception>
    public PdfPageWriter AddPage(double width, double height)
    {
        CheckOpen();
        CheckSide(width, nameof(width));
        CheckSide(height, nameof(height));
        PdfReference reference = File.Reserve();
        _pages.Add((reference, new Matrix3x2D(1, 0, 0, -1, 0, height)));
        _added.Add(reference);
        return Open(new PdfPageWriter(this, reference, width, height));
    }

    /// <summary>Draws on a page the file already has, whose own content stays.</summary>
    /// <param name="page">The page, of the document that is added to.</param>
    /// <param name="isBeneath">Whether it is drawn beneath the page's content, and not over it.</param>
    /// <returns>What draws on the page, in the coordinates the page is shown in.</returns>
    /// <exception cref="ArgumentException">The page is of another document.</exception>
    /// <exception cref="InvalidOperationException">The page is being drawn on, or was drawn on by this writer.</exception>
    /// <exception cref="MalformedFileException">The page is not an object of its own, which cannot be changed.</exception>
    public PdfPageWriter DrawOn(PdfPage page, bool isBeneath = false)
    {
        ArgumentNullException.ThrowIfNull(page);
        CheckOpen();
        if (_source is null || page.File != _source)
            throw new ArgumentException("The page is of another document.", nameof(page));
        if (page.Number <= 0)
            throw new MalformedFileException("The page is not an object of its own.");
        if (!_changed.Add(page.Number))
            throw new InvalidOperationException("The page was drawn on before.");
        return Open(new PdfPageWriter(this, _pages[page.Index].Reference, page, isBeneath));
    }

    /// <summary>Adds a picture, which pages then draw with <see cref="PdfPageWriter.DrawPicture"/>.</summary>
    /// <param name="picture">
    /// The pixels, written with 8 bits a component and without loss. A colour profile of theirs is kept.
    /// </param>
    /// <exception cref="ArgumentException">The picture's format cannot be written.</exception>
    public PdfPicture AddPicture(PixelBuffer picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        CheckOpen();
        return new PdfPicture(this, PictureWriter.Write(File, picture), picture.Width, picture.Height);
    }

    /// <summary>Adds a JPEG file as it is, without a loss of quality or time.</summary>
    /// <param name="jpeg">The file. A turn that its EXIF data asks for is left to the caller.</param>
    /// <exception cref="ArgumentException">The picture has more than 8 bits a component.</exception>
    /// <exception cref="FileFormatException">The file is no JPEG file, or damaged.</exception>
    public PdfPicture AddJpeg(ReadOnlyMemory<byte> jpeg)
    {
        CheckOpen();
        (PdfReference reference, int width, int height) = PictureWriter.WriteJpeg(File, jpeg);
        return new PdfPicture(this, reference, width, height);
    }

    /// <summary>Puts a file into this one, which replaces one of the same name.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="content">Its bytes.</param>
    /// <param name="mediaType">What it is, such as <c>text/csv</c>.</param>
    /// <param name="description">What is said about it.</param>
    /// <param name="modified">When it was last changed.</param>
    public void Attach(
        string name,
        ReadOnlyMemory<byte> content,
        string? mediaType = null,
        string? description = null,
        DateTimeOffset? modified = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        CheckOpen();
        PdfString written = Values.Text(name);
        PdfDictionary dictionary = Values.Dictionary(
            ("Type", Values.Name("EmbeddedFile")),
            ("Subtype", mediaType is null ? null : Values.Name(mediaType)),
            (
                "Params",
                Values.Dictionary(
                    ("Size", Values.Integer(content.Length)),
                    ("ModDate", modified is { } time ? Values.Date(time) : null)
                )
            )
        );
        PdfReference data = File.AddStream(dictionary, content);
        PdfReference file = File.Add(
            Values.Dictionary(
                ("Type", Values.Name("Filespec")),
                ("F", written),
                ("UF", written),
                ("Desc", description is null ? null : Values.Text(description)),
                ("EF", Values.Dictionary(("F", data), ("UF", data)))
            )
        );
        _attachments.RemoveAll(other => other.Name.Bytes.SequenceEqual(written.Bytes));
        _attachments.Add((written, file));
    }

    /// <summary>Writes the pages that are still open and all that is left, after which the file is whole.</summary>
    /// <exception cref="InvalidOperationException">
    /// The file is finished, it has no page, or a link or bookmark leads to a page that is not there.
    /// </exception>
    /// <exception cref="FileFormatException">A font that was used is damaged.</exception>
    public void Finish()
    {
        CheckOpen();
        if (_pages.Count == 0)
            throw new InvalidOperationException("The file has no page.");
        foreach (PdfPageWriter page in _open.ToArray())
            page.Dispose();
        foreach (Action rest in _atEnd)
            rest();
        foreach (FontWriter font in _fonts.Values)
            font.Write(File, CancellationToken);
        PdfDictionary catalog = _source?.Root ?? Values.Dictionary(("Type", Values.Name("Catalog")));
        PdfDictionary changed = ChangeCatalog(catalog);
        PdfObject root = _trailer.GetWritten("Root") ?? File.Reserve();
        if (!ReferenceEquals(changed, catalog))
            root = Rewrite(root, changed);
        PdfObject? info = _trailer.GetWritten("Info");
        PdfDictionary about = Describe(_source?.Trailer.GetDictionary("Info") ?? PdfDictionary.Empty);
        if (about.Count > 0 && HasDescription())
            info = Rewrite(info ?? File.Reserve(), about);
        File.Finish(_trailer.With(("Root", root), ("Info", info)));
        IsFinished = true;
    }

    /// <summary>Gives up what the writer holds. A file that is not finished cannot be read.</summary>
    public void Dispose()
    {
        IsFinished = true;
        _open.Clear();
        File.Dispose();
    }

    internal void AtEnd(Action rest) => _atEnd.Add(rest);

    internal void Close(PdfPageWriter page) => _open.Remove(page);

    internal PdfArray GetDestination(int pageIndex, double? top)
    {
        if (pageIndex >= _pages.Count)
            throw new InvalidOperationException($"A link or bookmark leads to page {pageIndex}, and there are {_pages.Count}.");
        (PdfReference reference, Matrix3x2D toPage) = _pages[pageIndex];
        PointD place = toPage.Transform(new PointD(0, top ?? 0));
        return Values.Array(
            reference,
            Values.Name("XYZ"),
            Values.Number(Math.Round(place.X, 3)),
            Values.Number(Math.Round(place.Y, 3)),
            PdfNull.Instance
        );
    }

    internal FontWriter GetFont(FontInstance font)
    {
        if (!_fonts.TryGetValue(font, out FontWriter? writer))
            _fonts.Add(font, writer = new FontWriter(font, File.Reserve()));
        return writer;
    }

    internal PdfReference GetLook(PageLook look)
    {
        if (!_looks.TryGetValue(look, out PdfReference? reference))
        {
            reference = File.Add(
                Values.Dictionary(
                    ("Type", Values.Name("ExtGState")),
                    ("ca", Values.Number(look.FillAlpha)),
                    ("CA", Values.Number(look.StrokeAlpha)),
                    ("BM", Values.Name(look.Blend.ToString()))
                )
            );
            _looks.Add(look, reference);
        }

        return reference;
    }

    internal PdfReference? GetShading(GradientPaint paint, bool isAlpha)
    {
        ConditionalWeakTable<Paint, PdfReference> known = isAlpha ? _alphas : _colors;
        if (known.TryGetValue(paint, out PdfReference? reference))
            return reference;
        if (ShadingWriter.Create(paint, isAlpha) is not { } shading)
            return null;
        reference = File.Add(shading);
        known.Add(paint, reference);
        return reference;
    }

    internal PdfReference GetPicture(ImagePaint paint)
    {
        if (_pictures.TryGetValue(paint, out PdfReference? reference))
            return reference;
        using PixelBuffer picture = PixelBuffer.Allocate(paint.Width, paint.Height, PixelFormat.Rgba8);
        Vector4[] colors = new Vector4[paint.Width];
        for (int y = 0; y < paint.Height; y++)
        {
            paint.ReadRow(y, colors);
            PaintPixels.Write(colors, picture.GetRow(0, y));
        }

        reference = PictureWriter.Write(File, picture);
        _pictures.Add(paint, reference);
        return reference;
    }

    /// <summary>A pattern that repeats a picture in both directions.</summary>
    internal PdfReference GetTile(ImagePaint paint, Matrix3x2D matrix)
    {
        var resources = new PageResources("D");
        var content = new SyntaxWriter();
        content.Matrix(new Matrix3x2D(paint.Width, 0, 0, -paint.Height, 0, paint.Height)).Raw("cm ");
        content.Name(resources.Add("XObject", GetPicture(paint))).Operator("Do");
        PdfDictionary pattern = Values.Dictionary(
            ("Type", Values.Name("Pattern")),
            ("PatternType", Values.Integer(1)),
            ("PaintType", Values.Integer(1)),
            ("TilingType", Values.Integer(1)),
            ("BBox", Values.Numbers(0, 0, paint.Width, paint.Height)),
            ("XStep", Values.Integer(paint.Width)),
            ("YStep", Values.Integer(paint.Height)),
            ("Matrix", Values.Matrix(matrix)),
            ("Resources", resources.ToDictionary(PdfDictionary.Empty))
        );
        return File.AddStream(pattern, content.Written);
    }

    private PdfPageWriter Open(PdfPageWriter page)
    {
        _open.Add(page);
        return page;
    }

    // Writes a new value of an object, or a new object where the value was a part of another.
    private PdfReference Rewrite(PdfObject before, PdfDictionary value)
    {
        PdfReference reference = before as PdfReference ?? File.Reserve();
        File.Write(reference.Number, value);
        return reference;
    }

    private PdfDictionary ChangeCatalog(PdfDictionary catalog)
    {
        if (_added.Count > 0)
        {
            WritePageTree(catalog);
            if ((catalog.GetWritten("Pages") as PdfReference)?.Number != _pageTree.Number)
                catalog = catalog.With(("Pages", _pageTree));
        }

        if (Options.Language is { } language)
            catalog = catalog.With(("Lang", Values.Text(language)));
        if (Bookmarks.Count > 0)
            catalog = catalog.With(("Outlines", OutlineWriter.Write(this, Bookmarks, catalog)));
        if (_attachments.Count > 0)
            catalog = catalog.With(("Names", NameAttachments(catalog.GetDictionary("Names") ?? PdfDictionary.Empty)));
        return catalog;
    }

    private void WritePageTree(PdfDictionary catalog)
    {
        PdfDictionary before = catalog.GetDictionary("Pages") ?? PdfDictionary.Empty;
        // The number of one that is missing may be a new object's by now.
        PdfObject[] kids =
            before.GetArray("Kids") is { } old ? [.. old.Items.Where((_, i) => old.GetDictionary(i) is not null)]
            : catalog.GetWritten("Pages") is PdfReference page ? [page]
            : [];
        if (before.GetArray("Kids") is null)
            before = Values.Dictionary(("Type", Values.Name("Pages")));
        File.Write(
            _pageTree.Number,
            before.With(("Kids", Values.Array([.. kids, .. _added])), ("Count", Values.Integer(_pages.Count)))
        );
    }

    private PdfDictionary NameAttachments(PdfDictionary names)
    {
        var all = new SortedDictionary<string, (PdfString Name, PdfObject File)>(StringComparer.Ordinal);
        if (_source is not null)
        {
            foreach (
                (byte[] name, PdfObject file) in NameTree.Read(
                    names.GetDictionary("EmbeddedFiles"),
                    _source.Structure,
                    CancellationToken
                )
            )
                all[Convert.ToHexString(name)] = (new PdfString(name, true), file);
        }

        foreach ((PdfString Name, PdfObject File) attachment in _attachments)
            all[Convert.ToHexString(attachment.Name.Bytes)] = attachment;
        return names.With(
            (
                "EmbeddedFiles",
                Values.Dictionary(("Names", Values.Array(all.Values.SelectMany(one => (PdfObject[])[one.Name, one.File]))))
            )
        );
    }

    private bool HasDescription() =>
        (Options.Title ?? Options.Author ?? Options.Subject ?? Options.Keywords ?? Options.Creator) is not null
        || Options.Created is not null
        || Options.Modified is not null;

    private PdfDictionary Describe(PdfDictionary info)
    {
        SetText("Title", Options.Title);
        SetText("Author", Options.Author);
        SetText("Subject", Options.Subject);
        SetText("Keywords", Options.Keywords);
        SetText("Creator", Options.Creator);
        if (Options.Created is { } created)
            info = info.With(("CreationDate", Values.Date(created)));
        if (Options.Modified is { } modified)
            info = info.With(("ModDate", Values.Date(modified)));
        return info;

        void SetText(string key, string? value)
        {
            if (value is not null)
                info = info.With((key, Values.Text(value)));
        }
    }

    private void CheckOpen()
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (IsFinished)
            throw new InvalidOperationException("The file is already written.");
    }

    private static void CheckSide(double value, string name)
    {
        const double SmallestPage = 3;
        if (!(value is >= SmallestPage and <= LargestPage))
            throw new ArgumentOutOfRangeException(name, value, $"A page's side is from {SmallestPage} to {LargestPage} points.");
    }
}
