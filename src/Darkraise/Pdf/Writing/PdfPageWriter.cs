using System.Numerics;
using System.Text;
using Darkraise.Graphics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Annotations;
using Darkraise.Pdf.Objects;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Pdf.Writing;

/// <summary>
/// Draws on a page of a <see cref="PdfWriter"/>, as a <see cref="Canvas"/> draws on a picture: in points of 1/72 inch from the
/// page's upper left corner, with y growing downwards.
/// </summary>
/// <remarks>
/// Paths, text, plain colours, gradients along a line or between two circles, and pictures stay what they are at any size.
/// Any other paint, and a gradient that repeats, is drawn as a picture of <see cref="PdfWriterOptions.PaintResolution"/>.
/// <see cref="Dispose"/> writes the page, and <see cref="PdfWriter.Finish"/> those that are still open. A page is drawn on by
/// one thread at a time, and so are the pages of one writer.
/// </remarks>
public sealed class PdfPageWriter : IDisposable
{
    private static readonly string[] s_digits = [.. Enumerable.Range(0, 10).Select(count => "0." + new string('#', count))];

    private readonly PdfWriter _writer;
    private readonly PageEntry _entry;
    private readonly PdfDictionary _page;
    private readonly PdfDictionary _resources;
    private readonly string _prefix;
    private readonly bool _isBeneath;
    private readonly bool _isAddition;
    private readonly Matrix3x2D _toPage;
    private readonly List<PdfObject> _annotations = [];
    private readonly Stack<Level> _levels = [];
    private Level _level;
    private State _state = State.Start;
    private readonly int _start;
    private bool _isWritten;

    internal PdfPageWriter(PdfWriter writer, PageEntry entry, double width, double height)
    {
        (_writer, _entry, Width, Height) = (writer, entry, width, height);
        (_resources, _prefix) = (PdfDictionary.Empty, "D");
        _page = Values.Dictionary(
            ("Type", Values.Name("Page")),
            ("Parent", writer.PageTree),
            ("MediaBox", Values.Numbers(0, 0, width, height)),
            // A file that is gone on with may turn or cut all its pages.
            ("CropBox", writer.IsAddition ? Values.Numbers(0, 0, width, height) : null),
            ("Rotate", writer.IsAddition ? Values.Integer(0) : null)
        );
        _toPage = new Matrix3x2D(1, 0, 0, -1, 0, height);
        _level = new Level(new PageResources(_prefix), _toPage);
        _level.Content.Matrix(_toPage).Operator("cm");
        _start = _level.Content.Written.Length;
    }

    internal PdfPageWriter(PdfWriter writer, PageEntry entry, PdfPage page, bool isBeneath)
    {
        (_writer, _entry, Width, Height) = (writer, entry, page.Width, page.Height);
        (_page, _resources, _isBeneath, _isAddition) = (page.Dictionary, page.Resources, isBeneath, true);
        _prefix = PageResources.FindPrefix(_resources);
        _toPage = page.ToView.Invert();
        _level = new Level(new PageResources(_prefix), _toPage);
        _level.Content.Matrix(_toPage).Operator("cm");
        _start = _level.Content.Written.Length;
    }

    /// <summary>The width of the page as it is shown, in points.</summary>
    public double Width { get; }

    /// <summary>The height of the page as it is shown, in points.</summary>
    public double Height { get; }

    /// <summary>From the coordinates that are drawn in to points from the page's upper left corner.</summary>
    public Matrix3x2D Matrix => _state.Matrix;

    /// <summary>How much of what is drawn covers what lies under it, from 0 to 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 0 to 1.</exception>
    public double Opacity
    {
        get => _state.Opacity;
        set =>
            _state = value is >= 0 and <= 1
                ? _state with
                {
                    Opacity = value,
                }
                : throw new ArgumentOutOfRangeException(nameof(value), value, "The opacity is from 0 to 1.");
    }

    /// <summary>How what is drawn mixes with what lies under it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of the enumeration's.</exception>
    public PaintBlend Blend
    {
        get => _state.Blend;
        set =>
            _state = Enum.IsDefined(value)
                ? _state with
                {
                    Blend = value,
                }
                : throw new ArgumentOutOfRangeException(nameof(value), value, "The blend is one of the enumeration's values.");
    }

    /// <summary>Keeps the matrix, the clip, the opacity and the blend for <see cref="Restore"/>.</summary>
    public void Save()
    {
        Content.Operator("q");
        _level.States.Push(_state);
    }

    /// <summary>Goes back to what the last <see cref="Save"/> kept.</summary>
    /// <exception cref="InvalidOperationException">Nothing is kept since the group began.</exception>
    public void Restore()
    {
        if (_level.States.Count == 0)
            throw new InvalidOperationException("There is no saved state to go back to.");
        Content.Operator("Q");
        _state = _level.States.Pop();
    }

    /// <summary>Moves, turns or scales what is drawn from here on.</summary>
    /// <param name="matrix">From the new coordinates to those so far.</param>
    /// <exception cref="ArgumentOutOfRangeException">The matrix holds a number that is not finite.</exception>
    public void Transform(Matrix3x2D matrix)
    {
        Content.Matrix(matrix).Operator("cm");
        _state = _state with { Matrix = _state.Matrix * matrix };
    }

    /// <summary>Leaves out what is drawn outside of a path from here on.</summary>
    /// <param name="path">The path; an empty one leaves out everything.</param>
    /// <param name="rule">What is inside of it.</param>
    public void Clip(GraphicsPath path, FillRule rule = FillRule.NonZero)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.IsEmpty)
            path = GraphicsPath.Rectangle(new RectD(0, 0, 0, 0));
        WritePath(path);
        Content.Operator(rule == FillRule.EvenOdd ? "W* n" : "W n");
    }

    /// <summary>Fills a path.</summary>
    /// <param name="path">The path.</param>
    /// <param name="paint">The colours.</param>
    /// <param name="rule">What is inside of the path.</param>
    public void Fill(GraphicsPath path, Paint paint, FillRule rule = FillRule.NonZero)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(paint);
        if (path.IsEmpty)
            return;
        bool isEvenOdd = rule == FillRule.EvenOdd;
        Draw(
            paint,
            path.GetControlBounds(),
            isStroke: false,
            isClip =>
            {
                WritePath(path);
                Content.Operator(
                    (isClip, isEvenOdd) switch
                    {
                        (true, true) => "W* n",
                        (true, false) => "W n",
                        (false, true) => "f*",
                        _ => "f",
                    }
                );
            }
        );
    }

    /// <summary>Draws along a path.</summary>
    /// <param name="path">The path.</param>
    /// <param name="stroke">The pen. One of no width draws the thinnest line that can be shown.</param>
    /// <param name="paint">The colours.</param>
    public void Stroke(GraphicsPath path, Stroke stroke, Paint paint)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(stroke);
        ArgumentNullException.ThrowIfNull(paint);
        if (path.IsEmpty)
            return;
        // PDF has no pen that cuts its miters off.
        if (stroke.Join == LineJoin.MiterClip)
        {
            Fill(stroke.GetOutline(path, Matrix3x2D.Identity), paint);
            return;
        }

        RectD bounds = path.GetControlBounds();
        double reach = Math.Max(stroke.Width, 1) * Math.Max(stroke.MiterLimit, 1.5);
        bounds = new RectD(bounds.X - reach, bounds.Y - reach, bounds.Width + (2 * reach), bounds.Height + (2 * reach));
        Draw(
            paint,
            bounds,
            isStroke: true,
            isClip =>
            {
                if (isClip)
                {
                    WritePath(stroke.GetOutline(path, Matrix3x2D.Identity));
                    Content.Operator("W n");
                    return;
                }

                WritePen(stroke);
                WritePath(path);
                Content.Operator("S");
            }
        );
    }

    /// <summary>Draws a picture into a rectangle.</summary>
    /// <param name="picture">The picture, which this page's writer holds.</param>
    /// <param name="place">Where it is drawn, whatever its own proportions are.</param>
    /// <exception cref="ArgumentException">Another writer holds the picture.</exception>
    public void DrawPicture(PdfPicture picture, RectD place)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (picture.Writer != _writer)
            throw new ArgumentException("Another writer holds the picture.", nameof(picture));
        WriteLook(1, isStroke: false);
        ShowPicture(picture.Reference, new Matrix3x2D(place.Width, 0, 0, place.Height, place.X, place.Y));
    }

    /// <summary>Draws text on one line, with the kerning, ligatures and order of its script.</summary>
    /// <param name="text">The text, of one paragraph.</param>
    /// <param name="font">The font.</param>
    /// <param name="size">How large an em is drawn.</param>
    /// <param name="origin">Where the text's left end is, on its baseline.</param>
    /// <param name="paint">The colours; null for text that is found and copied, but not seen, as over a scanned page.</param>
    /// <returns>Where the text's right end is.</returns>
    /// <exception cref="ArgumentException">A size is not a positive finite number.</exception>
    public PointD DrawText(string text, ShapingFont font, double size, PointD origin, Paint? paint)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        if (text.Length == 0)
            return origin;
        var style = new TextStyleRun(0, text.Length, new FontFallback([font]), (float)size, [], null);
        TextBlock block = TextBlock.Create(text, [style], Darkraise.Text.Unicode.BidiDirection.Auto, _writer.CancellationToken);
        foreach (TextLine line in block.BreakLines(float.MaxValue, LineOverflow.Overflow, _writer.CancellationToken))
        {
            DrawText(text, line, origin, paint);
            origin = origin with { X = origin.X + line.Width };
        }

        return origin;
    }

    /// <summary>Draws a line of a <see cref="TextBlock"/>.</summary>
    /// <param name="text">The block's text.</param>
    /// <param name="line">The line.</param>
    /// <param name="origin">Where the line's left end is, on its baseline.</param>
    /// <param name="paint">The colours; null for text that is found and copied, but not seen.</param>
    public void DrawText(string text, TextLine line, PointD origin, Paint? paint)
    {
        ArgumentNullException.ThrowIfNull(line);
        foreach (LineRun run in line.Runs)
            DrawText(text, run.Run, origin with { X = origin.X + run.X }, run.Size, paint);
    }

    /// <summary>Draws shaped text on one baseline.</summary>
    /// <param name="text">The text that was shaped.</param>
    /// <param name="run">What the shaper made of it, or of a part of it.</param>
    /// <param name="origin">Where the run's pen starts.</param>
    /// <param name="size">How large an em is drawn.</param>
    /// <param name="paint">The colours; null for text that is found and copied, but not seen.</param>
    /// <returns>Where the pen ends.</returns>
    /// <exception cref="ArgumentException">The run is not of this text.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative or not a finite number.</exception>
    public PointD DrawText(string text, GlyphRun run, PointD origin, double size, Paint? paint)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(run);
        if (run.Start + run.Length > text.Length)
            throw new ArgumentException("The run is of another text.", nameof(run));
        if (!(size >= 0 && double.IsFinite(size)))
            throw new ArgumentOutOfRangeException(nameof(size), size, "The size is a number from 0.");
        const string Shown = "0 Tr",
            Hidden = "3 Tr",
            Clipping = "7 Tr";
        FontWriter own = _writer.GetFont(run.Font.Instance, run.Direction == ShapingDirection.TopToBottom);
        var writer = new TextWriter(own, run, text, size, Digits);
        PointD end = writer.Write(origin);
        if (size == 0 || run.Glyphs.IsEmpty)
            return end;
        string font = _level.Resources.Add("Font", own.Reference);
        if (paint is null)
            Write(Hidden);
        else
            Draw(paint, null, isStroke: false, isClip => Write(isClip ? Clipping : Shown));
        return end;

        void Write(string mode) =>
            Content.Raw("BT ").Name(font).Number(size).Raw("Tf ").Operator(mode).Raw(writer.Content.Written.Span).Operator("ET");
    }

    /// <summary>
    /// Puts text over a part of the page where it can be found, marked and copied but is not seen, as over the picture of a
    /// word. It is stretched to that part, and needs no font.
    /// </summary>
    /// <param name="text">The text, on one line.</param>
    /// <param name="place">The part, in the coordinates that are drawn in now.</param>
    /// <exception cref="ArgumentException">The part is empty, or a number of it is not finite.</exception>
    public void AddHiddenText(string text, RectD place)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!(place is { Width: > 0, Height: > 0 } && double.IsFinite(place.X + place.Y + place.Width + place.Height)))
            throw new ArgumentException("The place of a text is not empty.", nameof(place));
        AddHiddenText([(text, place.X, place.Width)], place.Y, place.Height);
    }

    /// <summary>
    /// Writes hidden words in one piece, which programs keep on one line also when it is not level. They all have the letters of the
    /// widest one, which lie over each other in the rest.
    /// </summary>
    internal void AddHiddenText(IReadOnlyList<(string Text, double X, double Width)> words, double y, double height)
    {
        HiddenFont font = _writer.HiddenFont;
        (ushort[] Codes, double X, double Width)[] all =
        [
            .. words
                .Where(word => word.Text.Length > 0)
                .Select(word => ((ushort[])[.. GetVisualOrder(word.Text).Select(font.GetCode)], word.X, word.Width)),
        ];
        if (all.Length == 0)
            return;
        double widest = all.Max(word => word.Width / word.Codes.Length),
            // What a number in the text moves back by one.
            unit = widest / HiddenFont.Width / 1000,
            pen = all[0].X;
        string name = _level.Resources.Add("Font", font.Reference);
        Content.Raw("BT ").Name(name).Number(height).Raw("Tf 3 Tr ").Number(100 * unit * 1000 / height).Raw("Tz 1 0 0 -1 ");
        Content.Number(pen, Digits).Number(y + height, Digits).Raw("Tm [");
        foreach ((ushort[] codes, double x, double width) in all)
        {
            for (int i = 0; i < codes.Length; i++)
            {
                double back = Math.Round((pen - (x + i * width / codes.Length)) / unit, 2);
                if (back != 0)
                    Content.Number(back, "0.##");
                Content.Raw($"<{codes[i]:X4}>");
                pen += widest - back * unit;
            }
        }

        Content.Raw("] TJ 100 Tz ").Operator("ET");
    }

    // Programs find the order of the text by where it is, so what is read from the right is written from there.
    private IEnumerable<Rune> GetVisualOrder(string text)
    {
        BidiParagraph paragraph = BidiParagraph.Create(text, BidiDirection.Auto, _writer.CancellationToken);
        foreach (BidiRun run in paragraph.GetVisualRuns(0, text.Length))
        {
            IEnumerable<Rune> runes = text.Substring(run.Start, run.Length).EnumerateRunes();
            foreach (Rune rune in run.IsRightToLeft ? runes.Reverse() : runes)
                yield return rune;
        }
    }

    /// <summary>
    /// Begins a group, whose parts are drawn on each other first and then all together with the opacity and the blend of now.
    /// </summary>
    public void BeginGroup()
    {
        bool isFlat = Math.Abs(_state.Matrix.Determinant) < 1e-12;
        _levels.Push(_level);
        Matrix3x2D before = _state.Matrix;
        // The coordinates of the group are those that are drawn in now.
        _level = new Level(new PageResources(_prefix), isFlat ? Matrix3x2D.Identity : before.Invert())
        {
            IsFlat = isFlat,
            Outside = _state,
        };
        _state = State.Start with { Matrix = before };
    }

    /// <summary>Draws the group that was begun last.</summary>
    /// <exception cref="InvalidOperationException">No group was begun, or a state that was saved in it is not restored.</exception>
    public void EndGroup()
    {
        if (_levels.Count == 0)
            throw new InvalidOperationException("No group was begun.");
        if (_level.States.Count > 0)
            throw new InvalidOperationException("A state that was saved in the group is not restored.");
        Level group = _level;
        _level = _levels.Pop();
        _state = group.Outside;
        if (group.IsFlat || group.Content.Length == 0)
            return;
        PdfDictionary form = DescribeForm("DeviceRGB").With(("Resources", group.Resources.ToDictionary(PdfDictionary.Empty)));
        PdfReference reference = _writer.File.AddStream(form, group.Content.Written);
        WriteLook(1, isStroke: false);
        Content.Name(_level.Resources.Add("XObject", reference)).Operator("Do");
    }

    /// <summary>Makes a part of the page a link to an address.</summary>
    /// <param name="area">The part, in the coordinates that are drawn in now.</param>
    /// <param name="address">
    /// The address, such as <c>https://example.org/</c>. Its characters outside ASCII are written as percent signs and digits.
    /// </param>
    public void AddLink(RectD area, string address)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        PdfDictionary action = Values.Dictionary(("S", Values.Name("URI")), ("URI", Values.Address(address)));
        _annotations.Add(_writer.File.Add(DescribeLink(area).With(("A", action))));
    }

    /// <summary>Makes a part of the page a link to a page of the same file.</summary>
    /// <param name="area">The part, in the coordinates that are drawn in now.</param>
    /// <param name="pageIndex">The page, from 0, which may be added later.</param>
    /// <param name="top">What of it is shown at the top, in points from its upper edge; null for its start.</param>
    public void AddLink(RectD area, int pageIndex, double? top = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        AddLink(area, () => (pageIndex, top));
    }

    /// <summary>
    /// Makes a part of the page a link to a place that is asked for when the file is finished; null leaves it without one.
    /// </summary>
    internal void AddLink(RectD area, Func<(int PageIndex, double? Top)?> target)
    {
        PdfReference link = _writer.File.Reserve();
        _annotations.Add(link);
        PdfDictionary dictionary = DescribeLink(area);
        // Where that page's upper edge is, is known when all pages are there.
        _writer.AtEnd(() =>
            _writer.File.Write(
                link.Number,
                target() is { } place ? dictionary.With(("Dest", _writer.GetDestination(place.PageIndex, place.Top))) : dictionary
            )
        );
    }

    /// <summary>Puts a note or a mark on the page, which programs list, and people can move or answer.</summary>
    /// <param name="markup">The note, in the coordinates that are drawn in now.</param>
    /// <exception cref="ArgumentException">
    /// Notes of the kind cannot be made, or it has no place, or nothing that draws it.
    /// </exception>
    public void AddAnnotation(PdfMarkup markup)
    {
        ArgumentNullException.ThrowIfNull(markup);
        if (_isWritten || _writer.IsFinished)
            throw new InvalidOperationException("The page is already written.");
        _annotations.Add(new MarkupWriter(_writer, markup).Write(_entry.Reference, _toPage * _state.Matrix));
    }

    internal bool HasOpenGroup => _levels.Count > 0;

    /// <summary>Gives what was drawn as a form that others show.</summary>
    internal (PdfDictionary Dictionary, ReadOnlyMemory<byte> Content) FinishForm()
    {
        if (HasOpenGroup)
            throw new InvalidOperationException("A group is not ended.");
        if (_annotations.Count > 0)
            throw new InvalidOperationException("What a note or a signature looks like has no links or notes.");
        _isWritten = true;
        while (_level.States.TryPop(out _))
            _level.Content.Operator("Q");
        PdfDictionary form = Values.Dictionary(
            ("Type", Values.Name("XObject")),
            ("Subtype", Values.Name("Form")),
            ("BBox", Values.Numbers(0, 0, Width, Height)),
            ("Resources", _level.Resources.ToDictionary(PdfDictionary.Empty))
        );
        return (form, _level.Content.Written);
    }

    /// <summary>
    /// Writes the page, and nothing more can be drawn on it. A page with a group that is not ended is left as it is, and
    /// <see cref="PdfWriter.Finish"/> refuses it.
    /// </summary>
    public void Dispose()
    {
        // An error that ends the drawing before the group's end is on its way through here, and has to be the one that is seen.
        if (_isWritten || _writer.IsFinished || HasOpenGroup)
            return;
        _isWritten = true;
        while (_level.States.TryPop(out _))
            _level.Content.Operator("Q");
        PdfFileWriter file = _writer.File;
        PdfObject? contents;
        // A page that got notes alone shows what it did, which a signature may cover.
        bool isDrawnOn = _level.Content.Written.Length > _start;
        if (!isDrawnOn && _isAddition)
        {
            contents = _page.GetWritten("Contents");
        }
        else if (_isAddition)
        {
            contents = PageEntry.AddContent(file, _page, _level.Content.Written, _isBeneath);
        }
        else
        {
            contents = file.AddStream(PdfDictionary.Empty, _level.Content.Written);
        }

        PdfObject? links =
            _annotations.Count == 0
                ? _page.GetWritten("Annots")
                : Values.Array([.. _page.GetArray("Annots")?.Items ?? [], .. _annotations]);
        _entry.Dictionary = _page.With(
            ("Contents", contents),
            ("Resources", isDrawnOn || !_isAddition ? _level.Resources.ToDictionary(_resources) : _page.GetWritten("Resources")),
            ("Annots", links)
        );
        _writer.Close(this);
    }

    private SyntaxWriter Content =>
        _isWritten || _writer.IsFinished ? throw new InvalidOperationException("The page is already written.") : _level.Content;

    // How coordinates are written, so that they are right to a thousandth of a point on the page.
    private string Digits
    {
        get
        {
            Matrix3x2D m = _state.Matrix;
            double scale = Math.Sqrt(Math.Max((m.M11 * m.M11) + (m.M21 * m.M21), (m.M12 * m.M12) + (m.M22 * m.M22)));
            return s_digits[(int)Math.Clamp(Math.Ceiling(Math.Log10(scale)) + 3, 0, s_digits.Length - 1)];
        }
    }

    // Draws with a paint. The part is drawn as it is, or made the clip that a picture of the paint is drawn in.
    private void Draw(Paint paint, RectD? bounds, bool isStroke, Action<bool> part)
    {
        Matrix3x2D matrix = Matrix3x2D.Identity;
        Paint whole = paint;
        while (paint is TransformedPaint moved)
            (paint, matrix) = (moved.Inner, matrix * moved.Matrix);
        switch (paint)
        {
            case SolidPaint solid:
                WriteColor(solid.Color, isStroke);
                WriteLook(solid.Color.W, isStroke);
                part(false);
                return;
            case GradientPaint gradient when _writer.GetShading(gradient, isAlpha: false) is { } shading:
                DrawGradient(gradient, shading, matrix, isStroke, part);
                return;
            case ImagePaint { Horizontal: TileMode.None, Vertical: TileMode.None } image:
                WriteLook(1, isStroke: false);
                Save();
                part(true);
                ShowPicture(_writer.GetPicture(image), matrix * Matrix3x2D.Scale(image.Width, image.Height));
                Restore();
                return;
            case ImagePaint { Horizontal: TileMode.Repeat, Vertical: TileMode.Repeat } image:
                WritePattern(_writer.GetTile(image, _level.Base * _state.Matrix * matrix), isStroke);
                WriteLook(1, isStroke);
                part(false);
                return;
            default:
                DrawPainted(whole, bounds, part);
                return;
        }
    }

    private void DrawGradient(GradientPaint gradient, PdfReference shading, Matrix3x2D matrix, bool isStroke, Action<bool> part)
    {
        if (gradient.Stops.Any(stop => stop.Color.W < 1))
        {
            // In a group of its own, since PDFium lets a mask fade text twice.
            Save();
            WriteMask(_writer.GetShading(gradient, isAlpha: true)!, matrix);
            BeginGroup();
            Show();
            EndGroup();
            Restore();
        }
        else
        {
            Show();
        }

        void Show()
        {
            PdfReference pattern = _writer.File.Add(
                Values.Dictionary(
                    ("Type", Values.Name("Pattern")),
                    ("PatternType", Values.Integer(2)),
                    ("Shading", shading),
                    ("Matrix", Values.Matrix(_level.Base * _state.Matrix * matrix))
                )
            );
            WritePattern(pattern, isStroke);
            WriteLook(1, isStroke);
            part(false);
        }
    }

    // Lets through as much as the gradient's alpha is, which the shading has as a gray.
    private void WriteMask(PdfReference shading, Matrix3x2D matrix)
    {
        var resources = new PageResources(_prefix);
        var content = new SyntaxWriter();
        content.Matrix(matrix).Raw("cm ").Name(resources.Add("Shading", shading)).Operator("sh");
        PdfDictionary form = DescribeForm("DeviceGray").With(("Resources", resources.ToDictionary(PdfDictionary.Empty)));
        PdfReference state = _writer.File.Add(
            Values.Dictionary(
                ("Type", Values.Name("ExtGState")),
                (
                    "SMask",
                    Values.Dictionary(
                        ("Type", Values.Name("Mask")),
                        ("S", Values.Name("Luminosity")),
                        ("G", _writer.File.AddStream(form, content.Written))
                    )
                )
            )
        );
        Content.Name(_level.Resources.Add("ExtGState", state)).Operator("gs");
    }

    // A form that covers the page, in the coordinates that are drawn in now.
    private PdfDictionary DescribeForm(string space)
    {
        Matrix3x2D toLocal = Math.Abs(_state.Matrix.Determinant) < 1e-12 ? Matrix3x2D.Identity : _state.Matrix.Invert();
        RectD box = GetBounds(toLocal, new RectD(0, 0, Width, Height));
        return Values.Dictionary(
            ("Type", Values.Name("XObject")),
            ("Subtype", Values.Name("Form")),
            ("BBox", Values.Numbers(box.X, box.Y, box.X + box.Width, box.Y + box.Height)),
            ("Group", Values.Dictionary(("S", Values.Name("Transparency")), ("CS", Values.Name(space)), ("I", PdfBoolean.True)))
        );
    }

    // Asks the paint for its colours at so many places of the page that a picture of them can stand for it.
    private void DrawPainted(Paint paint, RectD? bounds, Action<bool> part)
    {
        const double MostPixels = 1 << 24;
        if (Math.Abs(_state.Matrix.Determinant) < 1e-12)
            return;
        RectD area = bounds is { } wanted ? GetBounds(_state.Matrix, wanted) : new RectD(0, 0, Width, Height);
        double left = Math.Max(area.X, 0),
            top = Math.Max(area.Y, 0),
            width = Math.Min(area.X + area.Width, Width) - left,
            height = Math.Min(area.Y + area.Height, Height) - top;
        if (!(width > 0 && height > 0))
            return;
        double scale = Math.Min(_writer.Options.PaintResolution / 72, Math.Sqrt(MostPixels / (width * height)));
        int columns = Math.Clamp((int)Math.Ceiling(width * scale), 1, 1 << 15),
            rows = Math.Clamp((int)Math.Ceiling(height * scale), 1, 1 << 15);
        Matrix3x2D place = _state.Matrix.Invert() * new Matrix3x2D(width, 0, 0, height, left, top);
        Matrix3x2D toPaint = place * Matrix3x2D.Scale(1.0 / columns, 1.0 / rows);
        using PixelBuffer picture = PixelBuffer.Allocate(columns, rows, PixelFormat.Rgba8);
        Vector4[] colors = new Vector4[columns];
        for (int y = 0; y < rows; y++)
        {
            _writer.CancellationToken.ThrowIfCancellationRequested();
            paint.Fill(toPaint, 0, y, colors);
            PaintPixels.Write(colors, picture.GetRow(0, y));
        }

        WriteLook(1, isStroke: false);
        Save();
        part(true);
        ShowPicture(PictureWriter.Write(_writer.File, picture), place);
        Restore();
    }

    // Shows a picture, whose corners are 0 and 1 in the matrix's coordinates. PDF draws them upside down.
    private void ShowPicture(PdfReference picture, Matrix3x2D place)
    {
        Content.Operator("q").Matrix(place * new Matrix3x2D(1, 0, 0, -1, 0, 1)).Raw("cm ");
        Content.Name(_level.Resources.Add("XObject", picture)).Operator("Do Q");
    }

    private void WritePath(GraphicsPath path)
    {
        string digits = Digits;
        SyntaxWriter content = Content;
        ReadOnlySpan<PointD> points = path.Points;
        PointD at = default;
        foreach (PathVerb verb in path.Verbs)
        {
            switch (verb)
            {
                case PathVerb.Move:
                    Point(points[0]).Operator("m");
                    break;
                case PathVerb.Line:
                    Point(points[0]).Operator("l");
                    break;
                case PathVerb.Quadratic:
                    Point(Between(at, points[0]));
                    Point(Between(points[1], points[0]));
                    Point(points[1]).Operator("c");
                    break;
                case PathVerb.Cubic:
                    Point(points[0]);
                    Point(points[1]);
                    Point(points[2]).Operator("c");
                    break;
                default:
                    content.Operator("h");
                    continue;
            }

            int count = verb switch
            {
                PathVerb.Quadratic => 2,
                PathVerb.Cubic => 3,
                _ => 1,
            };
            at = points[count - 1];
            points = points[count..];
        }

        SyntaxWriter Point(PointD point) => content.Number(point.X, digits).Number(point.Y, digits);

        // The control point of the cubic curve that is the same as the quadratic one.
        static PointD Between(PointD end, PointD control) =>
            new(end.X + ((control.X - end.X) * 2 / 3), end.Y + ((control.Y - end.Y) * 2 / 3));
    }

    private void WritePen(Stroke stroke)
    {
        string digits = Digits;
        SyntaxWriter content = Content;
        content.Number(stroke.Width, digits).Raw("w ").Integer((int)stroke.Cap).Raw("J ");
        content
            .Integer(
                (int)(
                    stroke.Join == LineJoin.Round ? 1
                    : stroke.Join == LineJoin.Bevel ? 2
                    : 0
                )
            )
            .Raw("j ");
        content.Number(Math.Max(stroke.MiterLimit, 1)).Raw("M [");
        double length = stroke.Dashes.Sum();
        if (length > 0)
        {
            foreach (double dash in stroke.Dashes)
                content.Number(dash, digits);
        }

        double period = length * (stroke.Dashes.Count % 2 == 0 ? 1 : 2),
            offset = length > 0 ? stroke.DashOffset % period : 0;
        content.Raw("] ").Number(offset < 0 ? offset + period : offset, digits).Operator("d");
    }

    private void WriteColor(Vector4 color, bool isStroke)
    {
        var text = new SyntaxWriter();
        for (int i = 0; i < 3; i++)
            text.Number(Math.Clamp(color[i], 0, 1), "0.####");
        SetColor(text.Raw(isStroke ? "RG" : "rg"), isStroke);
    }

    private void WritePattern(PdfReference pattern, bool isStroke)
    {
        var text = new SyntaxWriter();
        text.Raw(isStroke ? "/Pattern CS " : "/Pattern cs ").Name(_level.Resources.Add("Pattern", pattern));
        SetColor(text.Raw(isStroke ? "SCN" : "scn"), isStroke);
    }

    private void SetColor(SyntaxWriter text, bool isStroke)
    {
        string color = System.Text.Encoding.ASCII.GetString(text.Written.Span);
        if ((isStroke ? _state.StrokeColor : _state.FillColor) == color)
            return;
        Content.Operator(color);
        _state = isStroke ? _state with { StrokeColor = color } : _state with { FillColor = color };
    }

    // Writes the opacity and the blend, when they are not what they were.
    private void WriteLook(double alpha, bool isStroke)
    {
        alpha = Math.Round(Math.Clamp(alpha, 0, 1) * _state.Opacity, 4);
        PageLook look = isStroke
            ? _state.Look with
            {
                StrokeAlpha = alpha,
                Blend = _state.Blend,
            }
            : _state.Look with
            {
                FillAlpha = alpha,
                Blend = _state.Blend,
            };
        if (look == _state.Look)
            return;
        Content.Name(_level.Resources.Add("ExtGState", _writer.GetLook(look))).Operator("gs");
        _state = _state with { Look = look };
    }

    private PdfDictionary DescribeLink(RectD area)
    {
        RectD box = GetBounds(_toPage * _state.Matrix, area);
        return Values.Dictionary(
            ("Type", Values.Name("Annot")),
            ("Subtype", Values.Name("Link")),
            (
                "Rect",
                Values.Numbers(((double[])[box.X, box.Y, box.X + box.Width, box.Y + box.Height]).Select(v => Math.Round(v, 3)))
            ),
            ("Border", Values.Numbers(0, 0, 0)),
            // Printed too.
            ("F", Values.Integer(4))
        );
    }

    private static RectD GetBounds(in Matrix3x2D matrix, RectD area)
    {
        PointD a = matrix.Transform(new PointD(area.X, area.Y)),
            b = matrix.Transform(new PointD(area.X + area.Width, area.Y)),
            c = matrix.Transform(new PointD(area.X, area.Y + area.Height)),
            d = matrix.Transform(new PointD(area.X + area.Width, area.Y + area.Height));
        double left = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)),
            top = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
        return new RectD(
            left,
            top,
            Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) - left,
            Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) - top
        );
    }

    // What q keeps and Q brings back.
    private readonly record struct State(
        Matrix3x2D Matrix,
        double Opacity,
        PaintBlend Blend,
        string? FillColor,
        string? StrokeColor,
        PageLook Look
    )
    {
        internal static readonly State Start = new(Matrix3x2D.Identity, 1, PaintBlend.Normal, null, null, PageLook.Start);
    }

    // The page, or a group on it. Base leads from the page's points to the coordinates the content starts with.
    private sealed class Level(PageResources resources, Matrix3x2D toStart)
    {
        internal SyntaxWriter Content { get; } = new();

        internal Stack<State> States { get; } = [];

        internal PageResources Resources => resources;

        internal Matrix3x2D Base => toStart;

        /// <summary>Whether nothing of it can be seen, because it is drawn without a width or height.</summary>
        internal bool IsFlat { get; init; }

        /// <summary>The state around the group.</summary>
        internal State Outside { get; init; }
    }
}
