using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Annotations;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Navigation;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Security;
using Darkraise.Pdf.Signatures;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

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

    // What a box is called when it is ticked, where the file does not say.
    internal const string On = "Yes";

    private readonly PdfFile? _source;
    private readonly PdfReference _pageTree;
    private readonly List<PageEntry> _pages = [];
    private readonly Dictionary<PdfPage, PageEntry> _own = [];
    private readonly Dictionary<PdfDocument, PageCopier> _copiers = [];
    private readonly FormFiller _filler;
    private readonly SignatureWriter? _signature;
    private readonly List<PdfPageWriter> _open = [];
    private readonly List<Action> _atEnd = [];
    private readonly List<(PdfString Name, PdfObject File)> _attachments = [];
    private readonly Dictionary<(FontInstance Font, bool IsVertical), FontWriter> _fonts = [];
    private HiddenFont? _hiddenFont;
    private readonly Dictionary<PageLook, PdfReference> _looks = [];
    private readonly ConditionalWeakTable<Paint, PdfReference> _pictures = [];
    private readonly ConditionalWeakTable<Paint, PdfReference> _colors = [];
    private readonly ConditionalWeakTable<Paint, PdfReference> _alphas = [];
    private readonly HashSet<int> _changed = [];

    // What the trailer names, which is written at the end.
    private readonly HashSet<int> _reserved = [];
    private readonly HashSet<int> _pageNumbers = [];
    private readonly PdfDictionary _trailer;
    private bool _isArranged;
    private bool _isFlat;

    /// <summary>Starts a new file.</summary>
    /// <param name="output">Where it is written to. It stays open.</param>
    /// <param name="options">What the file says of itself, and how it is packed.</param>
    /// <param name="cancellationToken">Stops the writing at any of the calls.</param>
    public PdfWriter(Stream output, PdfWriterOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        (Options, CancellationToken) = (options ?? new PdfWriterOptions(), cancellationToken);
        _filler = new FormFiller(this);
        PdfDictionary? encryption = null;
        PdfSecurity? security = Options.Encryption is { } wanted ? PdfSecurity.Create(wanted, out encryption) : null;
        File = new PdfFileWriter(output, Options.UsesObjectStreams, Options.Compression, security, Options.Signing?.Digest);
        _trailer = Values.Dictionary(("Encrypt", encryption is null ? null : File.AddPlain(encryption)));
        _pageTree = File.Reserve();
        if (Options.Signing is { } signing)
            _signature = new SignatureWriter(this, signing, null);
    }

    private PdfWriter(PdfDocument document, Stream output, PdfWriterOptions options, CancellationToken cancellationToken)
    {
        (Options, CancellationToken, _source) = (options, cancellationToken, document.File);
        _filler = new FormFiller(this);
        IReadOnlyList<PdfPage> pages = document.Pages;
        File = new PdfFileWriter(output, _source, options.Compression, options.Signing?.Digest, cancellationToken);
        PdfDictionary trailer = _source.Trailer;
        foreach (string key in (ReadOnlySpan<string>)["Root", "Info", "Encrypt"])
        {
            if (trailer.GetWritten(key) is PdfReference one)
                _reserved.Add(one.Number);
        }

        foreach (PdfPage page in pages)
        {
            // One that is written inside another object, or is something else too, becomes an object of its own.
            bool isPart =
                !PdfFileWriter.IsUsable(page.Number) || _reserved.Contains(page.Number) || _source.Load(page.Number) is PdfStream;
            _isArranged |= isPart;
            PdfReference reference = isPart ? File.Reserve() : new PdfReference(_source, page.Number, 0);
            var entry = new PageEntry(reference, page.CropBox, page.Rotation) { Page = page };
            _pages.Add(entry);
            _own.Add(page, entry);
            _pageNumbers.Add(reference.Number);
        }

        _trailer = Values.Dictionary(
            ("Root", trailer.GetWritten("Root")),
            ("Info", trailer.GetWritten("Info")),
            (
                "Encrypt",
                trailer.GetWritten("Encrypt") is PdfReference far && !PdfFileWriter.IsUsable(far.Number)
                    ? far.Resolved
                    : trailer.GetWritten("Encrypt")
            )
        );
        // A page may stand in the place of the tree, which then needs a tree around it.
        bool isTree =
            _source.Root.GetWritten("Pages") is PdfReference { Resolved: PdfDictionary root }
            && root.GetArray("Kids") is not null;
        _pageTree =
            isTree
            && _source.Root.GetWritten("Pages") is PdfReference tree
            && PdfFileWriter.IsUsable(tree.Number)
            && !_reserved.Contains(tree.Number)
                ? tree
                : File.Reserve();
        // The pages of one that cannot be changed get another around them.
        _isArranged |=
            _pages.Count > 0
            && _source.Root.GetDictionary("Pages")?.GetArray("Kids") is not null
            && _source.Root.GetWritten("Pages") is PdfReference old
            && old.Number != _pageTree.Number;
        if (options.Signing is { } signing)
            _signature = new SignatureWriter(this, signing, document);
    }

    /// <summary>The bookmarks of the file, which are written after those a file already has.</summary>
    public IList<PdfBookmark> Bookmarks { get; } = [];

    /// <summary>
    /// What draws the text of a form field whose own font has not all its characters; null when there is none, and such a text
    /// is refused.
    /// </summary>
    public ShapingFont? FieldFont { get; set; }

    /// <summary>
    /// Whether the pages follow each other from right to left, as in an Arabic or a Hebrew book, so that programs show them in
    /// pairs that way: false unless set, and then a file that is gone on with keeps what it says. Programs that copy text
    /// also take each line for one from right to left then, which puts lines of other text in a wrong order.
    /// </summary>
    public bool IsRightToLeft { get; set; }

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
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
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
        var entry = new PageEntry(File.Reserve(), new PdfRectangle(0, 0, width, height), 0);
        _pages.Add(entry);
        return Open(new PdfPageWriter(this, entry, width, height));
    }

    /// <summary>Draws on a page the file already has, whose own content stays.</summary>
    /// <param name="page">The page, of the document that is added to.</param>
    /// <param name="isBeneath">Whether it is drawn beneath the page's content, and not over it.</param>
    /// <returns>What draws on the page, in the coordinates the page is shown in.</returns>
    /// <exception cref="ArgumentException">The page is of another document.</exception>
    /// <exception cref="InvalidOperationException">
    /// The page is being drawn on, or was drawn on by this writer, or was removed.
    /// </exception>
    public PdfPageWriter DrawOn(PdfPage page, bool isBeneath = false)
    {
        ArgumentNullException.ThrowIfNull(page);
        CheckOpen();
        if (_source is null || page.File != _source)
            throw new ArgumentException("The page is of another document.", nameof(page));
        PageEntry entry = _own[page];
        if (!_pages.Contains(entry))
            throw new InvalidOperationException("The page was removed.");
        if (!_changed.Add(entry.Reference.Number))
            throw new InvalidOperationException("The page was drawn on before.");
        return Open(new PdfPageWriter(this, entry, page, isBeneath));
    }

    /// <summary>
    /// Adds a copy of a page behind the others, with all that it shows, its form fields, notes, and the links that lead to
    /// addresses or to pages that are copied too.
    /// </summary>
    /// <param name="page">The page, whose document stays open at least until <see cref="Finish"/>.</param>
    /// <param name="isBeneath">Whether what is drawn lies beneath the page's content, and not over it.</param>
    /// <returns>What draws on the copy, in the coordinates the page is shown in.</returns>
    public PdfPageWriter AddPage(PdfPage page, bool isBeneath = false)
    {
        ArgumentNullException.ThrowIfNull(page);
        CheckOpen();
        using PdfFile.Stop stop = PdfFile.StopWith(CancellationToken);
        return Open(new PdfPageWriter(this, AddCopy(page), page, isBeneath));
    }

    /// <summary>Adds copies of pages behind the others, as <see cref="AddPage(PdfPage, bool)"/> does.</summary>
    /// <param name="pages">The pages, in the order they get, of one document or of several.</param>
    public void AddPages(IEnumerable<PdfPage> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        CheckOpen();
        using PdfFile.Stop stop = PdfFile.StopWith(CancellationToken);
        foreach (PdfPage page in pages)
            AddCopy(page ?? throw new ArgumentException("One of the pages is null.", nameof(pages)));
    }

    /// <summary>Puts a page to another place among the pages there are so far.</summary>
    /// <param name="from">The page, from 0.</param>
    /// <param name="to">The place it has afterwards.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such page or place.</exception>
    public void MovePage(int from, int to)
    {
        PageEntry entry = GetPage(from, nameof(from));
        GetPage(to, nameof(to));
        _pages.RemoveAt(from);
        _pages.Insert(to, entry);
        _isArranged = true;
    }

    /// <summary>
    /// Takes a page out. Its content stays in a file that is added to, where it can be found: to be rid of it, copy the
    /// other pages to a new file.
    /// </summary>
    /// <param name="index">The page, from 0.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such page.</exception>
    public void RemovePage(int index)
    {
        GetPage(index, nameof(index));
        _pages.RemoveAt(index);
        _isArranged = true;
    }

    /// <summary>Turns a page as a whole, with what is on it. What draws on it goes on as if it was not turned.</summary>
    /// <param name="index">The page, from 0.</param>
    /// <param name="degrees">How far it is turned clockwise: a multiple of 90, which is added to the turn it has.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such page, or it cannot be turned so far.</exception>
    public void TurnPage(int index, int degrees)
    {
        PageEntry entry = GetPage(index, nameof(index));
        if (degrees % 90 != 0)
            throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "A page is turned by quarters.");
        entry.Turn(degrees);
    }

    /// <summary>
    /// Takes a note, a mark or a link off its page, with the notes that answer it. What it said stays in the file, where it can
    /// be found: to be rid of it, copy the pages to a new file afterwards.
    /// </summary>
    /// <param name="annotation">The note, of the document that is added to.</param>
    /// <exception cref="ArgumentException">The note is of another document.</exception>
    public void RemoveAnnotation(PdfAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        CheckOpen();
        if (_source is null || annotation.Page.File != _source)
            throw new ArgumentException("The note is of another document.", nameof(annotation));
        HashSet<PdfDictionary> removed = _own[annotation.Page].Removed;
        var waiting = new Stack<PdfAnnotation>([annotation]);
        while (waiting.TryPop(out PdfAnnotation? note))
        {
            if (!removed.Add(note.Dictionary))
                continue;
            if (note.Dictionary.GetDictionary("Popup") is { } window)
                removed.Add(window);
            foreach (PdfAnnotation answer in note.Answers)
                waiting.Push(answer);
        }
    }

    /// <summary>
    /// Gives a form field a value, and draws it as it looks with it. The scripts of the form, which may calculate or check
    /// values, are not run.
    /// </summary>
    /// <param name="field">The field, of the document that is added to.</param>
    /// <param name="value">
    /// A text; the <see cref="PdfFieldOption.Value"/> of an entry; the <see cref="PdfFieldPlace.State"/> of the button that is
    /// on. Empty for none.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The field is of another document, or does not take the value: its text is too long, or there is no such entry or state.
    /// </exception>
    /// <exception cref="MalformedFileException">The field is written inside another object, which cannot be changed.</exception>
    /// <remarks>
    /// <see cref="Finish"/> throws <see cref="InvalidOperationException"/> when neither the field's font nor
    /// <see cref="FieldFont"/> can write the text.
    /// </remarks>
    public void SetField(PdfField field, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        SetField(field, value.Length == 0 ? [] : [value]);
    }

    /// <summary>Ticks a box, or takes the tick away.</summary>
    /// <param name="field">The field, of the document that is added to.</param>
    /// <param name="isOn">Whether it is ticked.</param>
    /// <exception cref="ArgumentException">The field is of another document, or no box to tick.</exception>
    /// <exception cref="MalformedFileException">The field is written inside another object, which cannot be changed.</exception>
    public void SetField(PdfField field, bool isOn)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Kind != PdfFieldKind.CheckBox)
            throw new ArgumentException($"The field '{field.Name}' is no box to tick.", nameof(field));
        SetField(field, isOn ? [field.Places.Select(place => place.State).FirstOrDefault(state => state is not null) ?? On] : []);
    }

    /// <summary>Gives a form field its values, of which only a list may take several.</summary>
    /// <param name="field">The field, of the document that is added to.</param>
    /// <param name="values">The values; none to leave it empty.</param>
    /// <exception cref="ArgumentException">The field is of another document, or does not take the values.</exception>
    /// <exception cref="MalformedFileException">The field is written inside another object, which cannot be changed.</exception>
    public void SetField(PdfField field, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(values);
        CheckOpen();
        if (field.File != _source)
            throw new ArgumentException("The field is of another document.", nameof(field));
        if (values.Count > 1 && !field.TakesSeveral)
            throw new ArgumentException($"The field '{field.Name}' takes one value.", nameof(values));
        bool isKnown = field.Kind switch
        {
            PdfFieldKind.Text => field.MaxLength is not { } most || values.All(value => value.Length <= most),
            PdfFieldKind.CheckBox or PdfFieldKind.RadioButtons => values.All(value =>
                field.Places.Any(place => place.State == value || (place.State is null && value.Length > 0))
            ),
            PdfFieldKind.DropDown or PdfFieldKind.ListBox => field.IsEditable
                || values.All(value => field.Options.Any(option => option.Value == value)),
            _ => false,
        };
        if (!isKnown)
            throw new ArgumentException($"The field '{field.Name}' does not take the value.", nameof(values));
        RequireOwn(field);
        _filler.Set(field, [.. values]);
    }

    /// <summary>
    /// Makes the form fields of all pages that were there or are copied a part of what the pages show, after which nothing
    /// is left to fill. Signatures end with it. Fields that are hidden are left out.
    /// </summary>
    /// <exception cref="InvalidOperationException">One of the fields is to be signed (<see cref="PdfSigning.FieldName"/>).</exception>
    public void FlattenForm()
    {
        CheckOpen();
        if (_signature is { IsNew: false })
            throw new InvalidOperationException("A field that is to be signed cannot be made flat. A new one can be signed.");
        _isFlat = true;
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
    /// The file is finished, it has no page, a group of a page is not ended, or a link or bookmark leads to a page that is not
    /// there.
    /// </exception>
    /// <exception cref="FileFormatException">A font that was used is damaged.</exception>
    public void Finish()
    {
        CheckOpen();
        if (_pages.Count == 0)
            throw new InvalidOperationException("The file has no page.");
        if (_open.Exists(page => page.HasOpenGroup))
            throw new InvalidOperationException("A group of a page is not ended.");
        using PdfFile.Stop stop = PdfFile.StopWith(CancellationToken);
        foreach (PdfPageWriter page in _open.ToArray())
            page.Dispose();
        PdfDictionary catalog = _source?.Root ?? Values.Dictionary(("Type", Values.Name("Catalog")));
        WritePages(catalog);
        foreach (Action rest in _atEnd)
            rest();
        foreach (FontWriter font in _fonts.Values)
            font.Write(File, CancellationToken);
        _hiddenFont?.Write(File);
        PdfDictionary changed = ChangeCatalog(catalog);
        PdfObject root = _trailer.GetWritten("Root") ?? File.Reserve();
        if (!ReferenceEquals(changed, catalog) || (root is PdfReference far && !PdfFileWriter.IsUsable(far.Number)))
            root = Rewrite(root, changed);
        PdfObject? info = _trailer.GetWritten("Info");
        PdfDictionary about = Describe(_source?.Trailer.GetDictionary("Info") ?? PdfDictionary.Empty);
        if (about.Count > 0 && (HasDescription() || (info is PdfReference old && !PdfFileWriter.IsUsable(old.Number))))
            info = Rewrite(info ?? File.Reserve(), about);
        _signature?.Write();
        File.Finish(_trailer.With(("Root", root), ("Info", info)), Options.Signing is { } signing ? signing.Sign : null);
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
        PdfReference reference = _pages[pageIndex].Reference;
        PointD place = _pages[pageIndex].ToPage.Transform(new PointD(0, top ?? 0));
        return Values.Array(
            reference,
            Values.Name("XYZ"),
            Values.Number(Math.Round(place.X, 3)),
            Values.Number(Math.Round(place.Y, 3)),
            PdfNull.Instance
        );
    }

    internal FontWriter GetFont(FontInstance font, bool isVertical = false)
    {
        if (!_fonts.TryGetValue((font, isVertical), out FontWriter? writer))
            _fonts.Add((font, isVertical), writer = new FontWriter(font, File.Reserve(), isVertical));
        return writer;
    }

    internal HiddenFont HiddenFont => _hiddenFont ??= new HiddenFont(File.Reserve());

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
        PdfReference reference = GetPlace(before);
        File.Write(reference.Number, value);
        return reference;
    }

    private PdfReference GetPlace(PdfObject before) =>
        Values.AsReference(before) is { } known && PdfFileWriter.IsUsable(known.Number) ? known : File.Reserve();

    private PdfDictionary ChangeCatalog(PdfDictionary catalog)
    {
        if (IsTreeNew)
        {
            WritePageTree(catalog);
            if ((catalog.GetWritten("Pages") as PdfReference)?.Number != _pageTree.Number)
                catalog = catalog.With(("Pages", _pageTree));
        }

        if (_isFlat)
            catalog = catalog.With(("AcroForm", null));
        if (Options.Language is { } language)
            catalog = catalog.With(("Lang", Values.Text(language)));
        if (IsRightToLeft)
        {
            PdfDictionary preferences = catalog.GetDictionary("ViewerPreferences") ?? PdfDictionary.Empty;
            catalog = catalog.With(("ViewerPreferences", preferences.With(("Direction", Values.Name("R2L")))));
        }

        if (HasDescription() && catalog["Metadata"] is PdfStream metadata)
            catalog = catalog.With(("Metadata", ChangeMetadata(catalog.GetWritten("Metadata")!, metadata)));
        if (Bookmarks.Count > 0)
            catalog = catalog.With(("Outlines", OutlineWriter.Write(this, Bookmarks, catalog)));
        foreach (PageCopier copier in _copiers.Values)
        {
            // The layers are known when everything that may lie on one is copied.
            copier.WriteWaiting();
            catalog = CatalogMerger.AddForm(catalog, copier);
            copier.WriteWaiting();
            catalog = CatalogMerger.AddLayers(catalog, copier);
            copier.WriteWaiting();
        }

        if (_signature is not null)
            catalog = _signature.ChangeCatalog(catalog);
        if (_attachments.Count > 0)
            catalog = catalog.With(("Names", NameAttachments(catalog.GetDictionary("Names") ?? PdfDictionary.Empty)));
        return catalog;
    }

    internal void RequireOwn(PdfField field)
    {
        if (field.Nodes.Concat(field.Widgets).Any(node => !IsOwn(node.Number)))
            throw new MalformedFileException($"The field '{field.Name}' is not an object of its own.");
    }

    /// <summary>Whether an object is neither a page nor one that the file is built on.</summary>
    internal bool IsOwn(int number) =>
        PdfFileWriter.IsUsable(number)
        && number != _pageTree.Number
        && !_reserved.Contains(number)
        && !_pageNumbers.Contains(number);

    // Whether the pages of the file are not those of its tree any more.
    private bool IsTreeNew => _isArranged || _pages.Any(IsNew);

    private static bool IsNew(PageEntry page) => page.Page is null || page.Copier is not null || page.IsSecond;

    private PageEntry GetPage(int index, string name)
    {
        CheckOpen();
        return index >= 0 && index < _pages.Count
            ? _pages[index]
            : throw new ArgumentOutOfRangeException(name, index, $"There are {_pages.Count} pages.");
    }

    private PageEntry AddCopy(PdfPage page)
    {
        PageCopier? copier = null;
        if (page.File != _source && !_copiers.TryGetValue(page.Document, out copier))
            _copiers.Add(page.Document, copier = new PageCopier(page.Document, File, CancellationToken));
        var entry = new PageEntry(File.Reserve(), page.CropBox, page.Rotation)
        {
            Page = page,
            Copier = copier,
            IsSecond = copier is null,
        };
        _pages.Add(entry);
        return entry;
    }

    private void WritePages(PdfDictionary catalog)
    {
        foreach (PageEntry page in _pages.Where(page => page.Removed.Count > 0))
        {
            PdfDictionary before = page.Dictionary ?? page.Page!.Dictionary;
            PdfObject[] kept =
            [
                .. (before.GetArray("Annots")?.Items ?? []).Where(note =>
                    note.Resolved is not PdfDictionary dictionary || !page.Removed.Contains(dictionary)
                ),
            ];
            page.Dictionary = before.With(("Annots", kept.Length == 0 ? null : Values.Array(kept)));
        }

        _signature?.Fill(_filler);
        _filler.Write();
        if (_isFlat)
        {
            foreach (PageEntry page in _pages)
            {
                if (page.Page is not null)
                    page.Dictionary = _filler.Flatten(page) ?? page.Dictionary;
            }
        }

        FieldNames names = CatalogMerger.GetFieldNames(catalog, _source?.Structure ?? new PdfWork(long.MaxValue, "names"));
        foreach (PageEntry page in _pages)
            page.Copier?.Prepare(page, names);
        _signature?.AddField(_pages, names);
        // A page that stood in the place of the tree gets one around it.
        bool isAlone = IsTreeNew && catalog.GetDictionary("Pages")?.GetArray("Kids") is null;
        foreach (PageEntry page in _pages)
        {
            CancellationToken.ThrowIfCancellationRequested();
            PdfDictionary? written = page.Dictionary;
            if (page.Copier is { } copier)
            {
                written = copier.Translate(page).With(("Parent", _pageTree));
                if (page.Added.Count > 0)
                    written = written.With(("Annots", Values.Array([.. written.GetArray("Annots")?.Items ?? [], .. page.Added])));
            }
            else if (page.Page is { } own && (page.IsSecond || _isArranged || isAlone))
            {
                written = PageEntry.GetWhole(written ?? own.Dictionary, own).With(("Parent", _pageTree));
            }

            if (page.IsTurned)
                written = (written ?? page.Page!.Dictionary).With(("Rotate", Values.Integer(page.Rotation)));
            if (written is not null)
                File.Write(page.Reference.Number, written);
        }
    }

    private void WritePageTree(PdfDictionary catalog)
    {
        PdfDictionary before = catalog.GetDictionary("Pages") ?? PdfDictionary.Empty;
        // One that is not a tree is a page, and one with another order has the pages without the nodes around them.
        bool isKept = !_isArranged && before.GetArray("Kids") is not null;
        IEnumerable<PdfObject> kids = _pages.Where(page => !isKept || IsNew(page)).Select(page => page.Reference);
        if (isKept)
            kids = before
                .GetArray("Kids")!
                .Items.Where((_, i) => before.GetArray("Kids")!.GetDictionary(i) is not null)
                .Concat(kids);
        else
            before = Values.Dictionary(("Type", Values.Name("Pages")));
        File.Write(_pageTree.Number, before.With(("Kids", Values.Array(kids)), ("Count", Values.Integer(_pages.Count))));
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

    // Metadata that cannot be read, or is too long, is left out, since it may say what is no longer so.
    private PdfReference? ChangeMetadata(PdfObject written, PdfStream metadata)
    {
        ReadOnlyMemory<byte> before = metadata.DecodeKnown(_source!.Structure, _source.Limits.MaxStreamBytes, CancellationToken);
        if (MetadataEditor.Change(before, Options, CancellationToken) is not { } after)
            return null;
        PdfReference reference = GetPlace(written);
        // Programs that know nothing of PDF look for it, so it is not packed.
        File.WriteStream(
            reference.Number,
            Values.Dictionary(("Type", Values.Name("Metadata")), ("Subtype", Values.Name("XML"))),
            after,
            isPacked: false
        );
        return reference;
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
