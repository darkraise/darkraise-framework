// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdftext/cpdf_textpage.cpp, core/fxcrt/fx_bidi.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Fonts;
using Darkraise.Pdf.Objects;
using Darkraise.Text.Unicode;

namespace Darkraise.Pdf.Text;

internal enum GlyphKind
{
    Shown,

    /// <summary>A blank or a line break that the page leaves to the distance.</summary>
    Generated,

    /// <summary>One whose font does not say its text, which its code stands for.</summary>
    Unmapped,

    /// <summary>A hyphen that breaks a word at the end of a line.</summary>
    Hyphen,

    /// <summary>A letter of a glyph that stands for more than one.</summary>
    Piece,

    /// <summary>A character of the text the file gives in place of what it shows.</summary>
    Replacement,
}

/// <summary>A character of a page.</summary>
/// <param name="Kind">Where it comes from.</param>
/// <param name="Code">The code of its glyph, or <see cref="NoCode"/>.</param>
/// <param name="Value">The character, or 0.</param>
/// <param name="Origin">Where its glyph begins on the page.</param>
/// <param name="Box">The box around the glyph.</param>
/// <param name="Matrix">From the text's space to the page's.</param>
/// <param name="Text">What it belongs to; null for a line break.</param>
internal readonly record struct PageGlyph(
    GlyphKind Kind,
    uint Code,
    int Value,
    Vector2 Origin,
    ContentBox Box,
    Matrix3x2 Matrix,
    TextObject? Text
)
{
    internal const uint NoCode = uint.MaxValue;

    /// <summary>What a glyph without a character is among characters.</summary>
    internal const int None = 0xFFFE;

    /// <summary>Whether it counts as text: no control character that a font gives a glyph.</summary>
    internal bool IsText =>
        Kind == GlyphKind.Generated
        || (
            Value == 0
                ? Code != 0
                : Kind == GlyphKind.Hyphen || Value is not (0x2 or 0x3 or 0x93 or 0x94 or 0x96 or 0x97 or 0x98 or None)
        );

    /// <summary>Whether it is in a run that the page marks as one from right to left.</summary>
    internal bool IsReversed => Text?.Mark?.Reversed is not null;

    /// <summary>Whether it is a <see cref="GlyphKind.Replacement"/> that stands among the glyphs of its line as it is seen.</summary>
    internal bool IsTurned { get; init; }

    /// <summary>The box that the font's height and the glyph's advance make, with the glyph's own.</summary>
    internal ContentBox GetFullBox()
    {
        if (Box.IsEmpty || Text is not { Size: not 0 } text || Code == NoCode)
            return Box;
        float size = text.Size;
        if (text.Font is CompositeFont { IsVertical: true } vertical)
        {
            (int x, int y) = vertical.GetVerticalOrigin(Code);
            float left = Origin.X + ((x - 500) * size / 1000),
                top = Origin.Y + (y * size / 1000),
                bottom = top + (vertical.GetVerticalAdvance(Code) * size / 1000);
            return new ContentBox(
                Math.Min(left, left + size),
                Math.Min(bottom, top),
                Math.Max(left, left + size),
                Math.Max(bottom, top)
            ).Union(Box);
        }

        int ascent = text.Font.Ascent,
            descent = text.Font.Descent;
        if (text.Font.Box.Top > text.Font.Box.Bottom)
        {
            ascent = Math.Min(ascent, text.Font.Box.Top);
            descent = Math.Max(descent, text.Font.Box.Bottom);
        }

        if (ascent == descent)
            return Box;
        Vector2 origin = Vector2.Transform(Origin, PageTextReader.Invert(Matrix));
        float width = text.GetAdvance(Code);
        return new ContentBox(origin.X, origin.Y + (descent * size / 1000), origin.X + width, origin.Y + (ascent * size / 1000))
            .Transform(Matrix)
            .Union(Box);
    }
}

/// <summary>Puts what a page shows into the order of its text, with the blanks and line breaks that distances stand for.</summary>
/// <remarks>
/// A page says only where its glyphs are. Texts that follow each other near one line are sorted along it, a gap wider than
/// about half a blank becomes a blank, a jump becomes a line break, and what runs to the left is turned into the order it is
/// read in.
/// </remarks>
internal sealed class PageTextReader
{
    private const float SmallSize = 0.01f;
    private const int BytesPerGlyph = 128;

    private readonly bool _runsToLeft;

    // Whether the page marks the runs that it shows from right to left. Chrome does so for all but those of one letter.
    private bool _marksRuns;
    private readonly int _width;
    private readonly int _height;
    private readonly Matrix3x2 _display;
    private readonly PdfWork _work;
    private readonly CancellationToken _cancellationToken;
    private readonly List<PageGlyph> _glyphs = [];
    private readonly List<int> _text = [];
    private readonly List<PageGlyph> _lineGlyphs = [];
    private readonly List<int> _lineText = [];
    private readonly List<PlacedText> _near = [];
    private Direction _direction;
    private TextObject? _previous;
    private Matrix3x2 _previousMatrix = Matrix3x2.Identity;
    private ContentBox _lineBox;

    private PageTextReader(PdfPage page, bool runsToLeft, PdfWork work, CancellationToken cancellationToken)
    {
        _runsToLeft = runsToLeft;
        _work = work;
        _cancellationToken = cancellationToken;
        PdfRectangle box = page.CropBox;
        bool isTurned = page.Rotation is 90 or 270;
        float width = (float)(isTurned ? box.Height : box.Width),
            height = (float)(isTurned ? box.Width : box.Height);
        _width = ToInt(width);
        _height = ToInt(height);
        float left = (float)box.Left,
            bottom = (float)box.Bottom,
            right = (float)box.Right,
            top = (float)box.Top;
        Matrix3x2 upright = page.Rotation switch
        {
            90 => new Matrix3x2(0, -1, 1, 0, -bottom, right),
            180 => new Matrix3x2(-1, 0, 0, -1, right, top),
            270 => new Matrix3x2(0, 1, -1, 0, top, -left),
            _ => new Matrix3x2(1, 0, 0, 1, -left, -bottom),
        };
        _display = upright * new Matrix3x2(1, 0, 0, -1, 0, height);
    }

    private enum Direction
    {
        Unknown,
        Horizontal,
        Vertical,
    }

    private enum Between
    {
        Nothing,
        Blank,
        LineBreak,
        Hyphen,
    }

    private enum ReplacementState
    {
        None,
        IsDone,
        IsDue,
    }

    /// <summary>The characters of a page, those of its text and the others.</summary>
    /// <param name="page">The page.</param>
    /// <param name="objects">What it shows.</param>
    /// <param name="runsToLeft">Whether the document says that it is read from right to left.</param>
    /// <param name="work">What the work is charged to.</param>
    /// <param name="cancellationToken">Stops it.</param>
    internal static List<PageGlyph> Read(
        PdfPage page,
        List<ContentObject> objects,
        bool runsToLeft,
        PdfWork work,
        CancellationToken cancellationToken
    )
    {
        var reader = new PageTextReader(page, runsToLeft, work, cancellationToken);
        reader._direction = reader.FindDirection(objects);
        reader._marksRuns = MarksRuns(objects);
        reader.Add(objects, Matrix3x2.Identity);
        reader.AddNear();
        reader.CloseLine();
        return reader._glyphs;
    }

    /// <summary>The inverse; the identity when there is none.</summary>
    internal static Matrix3x2 Invert(in Matrix3x2 matrix) =>
        Matrix3x2.Invert(matrix, out Matrix3x2 inverse) ? inverse : Matrix3x2.Identity;

    private static int ToInt(float value) => float.IsFinite(value) && value is > 0 and < int.MaxValue ? (int)value : 0;

    // Along which axis most of the page is covered with texts.
    private Direction FindDirection(List<ContentObject> objects)
    {
        if (_width == 0 || _height == 0)
            return Direction.Unknown;
        var across = new List<(int Start, int End)>();
        var up = new List<(int Start, int End)>();
        float lineHeight = 0;
        foreach (ContentObject item in objects)
        {
            if (item is not TextObject { Box: var box })
                continue;
            if (
                !float.IsFinite(box.Left)
                || !float.IsFinite(box.Right)
                || !float.IsFinite(box.Bottom)
                || !float.IsFinite(box.Top)
            )
                continue;
            (int Start, int End) x = (Clamp(box.Left, _width), Clamp(box.Right, _width)),
                y = (Clamp(box.Bottom, _height), Clamp(box.Top, _height));
            if (x.Start >= x.End || y.Start >= y.End)
                continue;
            across.Add(x);
            up.Add(y);
            if (lineHeight <= 0)
                lineHeight = box.Height;
        }

        int twoLines = (int)Math.Min(2 * lineHeight, int.MaxValue);
        (int length, float share) = Measure(up);
        if (length < twoLines)
            return Direction.Horizontal;
        (int lengthAcross, float shareAcross) = Measure(across);
        if (lengthAcross < twoLines)
            return Direction.Vertical;
        if (shareAcross > 0.8f || shareAcross > share)
            return Direction.Horizontal;
        return shareAcross < share ? Direction.Vertical : Direction.Unknown;

        static int Clamp(float value, int most) => (int)Math.Clamp(value, 0f, most);
    }

    // From the first covered place to the last, and how much of that is covered.
    private static (int Length, float Share) Measure(List<(int Start, int End)> spans)
    {
        if (spans.Count == 0)
            return (int.MinValue, 0);
        spans.Sort();
        long covered = 0;
        int end = spans[0].Start;
        foreach ((int start, int last) in spans)
        {
            covered += Math.Max(last - Math.Max(start, end), 0);
            end = Math.Max(end, last);
        }

        int length = end - spans[0].Start;
        return (length, (float)covered / length);
    }

    private void Add(IReadOnlyList<ContentObject> objects, in Matrix3x2 matrix)
    {
        for (int i = 0; i < objects.Count; i++)
        {
            if (objects[i] is FormObject form)
                Add(form.Objects, form.Matrix * matrix);
            else if (
                _marksRuns && objects[i] is TextObject { Mark: { Reversed: not null } or { Replacing.ReplacesToLeft: true } }
            )
                i = AddRun(objects, i, matrix);
            else if (objects[i] is TextObject text)
                Add(text, matrix, objects, i);
        }
    }

    private static bool MarksRuns(IReadOnlyList<ContentObject> objects) =>
        objects.Any(item => item.Mark?.Reversed is not null || (item is FormObject form && MarksRuns(form.Objects)));

    // Takes the texts of a run that the page marks as one from right to left, or that it gives such a text for, until one is on
    // another line, and returns the index of the last. Their places do not say which mark belongs to which letter, so they stay
    // together.
    private int AddRun(IReadOnlyList<ContentObject> objects, int first, in Matrix3x2 matrix)
    {
        var texts = new List<TextObject> { (TextObject)objects[first] };
        ContentMark? reversed = texts[0].Mark!.Reversed;
        ContentMark run = reversed ?? texts[0].Mark!.Replacing!;
        int last = first;
        for (
            int i = first + 1;
            i < objects.Count && (reversed is null ? objects[i].Mark?.Replacing : objects[i].Mark?.Reversed) == run;
            i++
        )
        {
            if (objects[i] is not TextObject text)
                break;
            if (!(Math.Abs(Above(text, texts[0])) <= Math.Abs(texts[0].Size)))
                break;
            texts.Add(text);
            last = i;
        }

        // The place of the run is that of its first letter on the line, and not of a mark of it, which is drawn before it.
        TextObject widest = GetWidest(texts);
        TextObject place = texts.First(text =>
            Math.Abs(text.Box.Width) >= SmallSize && Math.Abs(Above(text, widest)) < SmallSize || text == widest
        );
        if (place.Mark!.Replacing is { ActualText.Length: > 0 } replacing)
            place = GetWidest(texts.Where(text => text.Mark!.Replacing == replacing));
        Add(place, matrix, objects, last, texts);
        return last;
    }

    // How far a text is above the line of another, whichever way that one is turned, in its own space.
    private static float Above(TextObject text, TextObject other) =>
        Vector2.TransformNormal(text.Position - other.Position, Invert(other.Matrix)).Y;

    private static TextObject GetWidest(IEnumerable<TextObject> texts) => texts.MaxBy(text => Math.Abs(text.Box.Width))!;

    // Keeps the texts near one line together, sorted along it, until one is elsewhere.
    private void Add(
        TextObject text,
        in Matrix3x2 matrix,
        IReadOnlyList<ContentObject> objects,
        int index,
        List<TextObject>? run = null
    )
    {
        if (!(Math.Abs(text.Box.Width) >= SmallSize))
            return;
        _cancellationToken.ThrowIfCancellationRequested();
        var placed = new PlacedText(text, matrix, Vector2.Transform(Vector2.Transform(text.Position, matrix), _display), run);
        if (_near.Count == 0)
        {
            _near.Add(placed);
            return;
        }

        if (run is null && IsRepeated(text, objects, index))
            return;
        PlacedText previous = _near[^1];
        float previousWidth =
            Math.Abs(GetWidth(previous.Text.Codes[^1], previous.Text.Font) * previous.Text.Size / 1000)
            * PdfMatrix.GetScale(previous.Text.Matrix * previous.Matrix);
        float width = Math.Abs(GetWidth(text.Codes[0], text.Font) * text.Size / 1000) * PdfMatrix.GetScale(text.Matrix * matrix);
        if (Math.Abs(placed.Position.Y - previous.Position.Y) > Math.Max(previousWidth, width) / 2)
        {
            AddNear();
            _near.Add(placed);
            return;
        }

        int at = _near.Count;
        while (at > 0 && !(placed.Position.X >= _near[at - 1].Position.X))
            at--;
        _work.Charge(_near.Count - at);
        _near.Insert(at, placed);
    }

    // A text that is shown again next to itself is one that is made bold that way.
    private bool IsRepeated(TextObject text, IReadOnlyList<ContentObject> objects, int index)
    {
        const int TextsToCompare = 5;
        for (int i = index - 1, compared = 0; i >= 0 && compared < TextsToCompare; i--)
        {
            if (objects[i] is not TextObject other)
                continue;
            if (IsSame(other, text))
                return true;
            compared++;
        }

        return false;
    }

    private bool IsSame(TextObject text, TextObject before)
    {
        ContentBox shared = before.Box;
        if (shared.IsEmpty && text.Box.IsEmpty)
        {
            if (_glyphs.Count >= 2 && Math.Abs(shared.Left - text.Box.Left) > _glyphs[^2].Box.Width)
                return false;
        }
        else
        {
            shared = shared.Intersect(text.Box);
            if (shared.IsEmpty || Math.Abs(shared.Width - text.Box.Width) > text.Box.Width / 2 || before.Size != text.Size)
                return false;
        }

        if (!before.Codes.SequenceEqual(text.Codes))
            return false;
        Vector2 apart = Vector2.Abs(text.Position - before.Position);
        float width = GetWidth(before.Codes[^1], before.Font);
        float most = Math.Max(Math.Max(shared.Height, shared.Width), before.Size);
        return apart.X <= 0.9 * width * before.Size / 1000 && apart.Y <= most / 8;
    }

    private static int GetWidth(uint code, PdfFont font) =>
        code == PageGlyph.NoCode ? 0
        : font.GetWidth(code) is > 0 and int width ? width
        : font.GetBox(code) is var box ? Math.Max(box.Right - box.Left, 0)
        : 0;

    private void AddNear()
    {
        foreach (PlacedText placed in _near)
        {
            TextObject text = placed.Text;
            ReplacementState replacement = placed.Run is null ? GetReplacementState(text) : ReplacementState.None;
            ContentMark? replaced = _previous?.Mark?.Replacing;
            if (replacement == ReplacementState.IsDone)
            {
                (_previous, _previousMatrix) = (text, placed.Matrix);
                continue;
            }

            if (_previous is null)
            {
                _lineBox = text.Box;
            }
            else
            {
                Between between = FindBetween(text, placed.Matrix);
                _lineBox = between == Between.LineBreak ? text.Box : _lineBox.Union(text.Box);
                if (!Add(between, text, placed.Matrix))
                    continue;
            }

            if (placed.Run is { } run)
            {
                AddRun(run, replaced, placed.Matrix);
                (_previous, _previousMatrix) = (text, placed.Matrix);
                continue;
            }

            int first = _lineGlyphs.Count;
            bool isReversed =
                replacement == ReplacementState.IsDue
                    ? AddReplacement(text, text.Matrix * placed.Matrix)
                    : AddGlyphs(text, text.Matrix * placed.Matrix, placed.Matrix);
            if (isReversed && first < _lineGlyphs.Count)
            {
                _lineGlyphs.Reverse(first, _lineGlyphs.Count - first);
                _lineText.Reverse(first, _lineText.Count - first);
            }

            (_previous, _previousMatrix) = (text, placed.Matrix);
        }

        _near.Clear();
    }

    // Adds the letters of a run from right to left as they are seen, from the left, so that the whole of it can be turned round.
    private void AddRun(List<TextObject> run, ContentMark? replaced, in Matrix3x2 formMatrix)
    {
        for (int i = 0, next; i < run.Count; i = next)
        {
            next = i + 1;
            if (run[i].Mark!.Replacing is not { ActualText.Length: > 0 } mark)
            {
                AddGlyphs(run[i], run[i].Matrix * formMatrix, formMatrix);
                continue;
            }

            ContentBox box = run[i].Box;
            for (; next < run.Count && run[next].Mark!.Replacing == mark; next++)
                box = box.Union(run[next].Box);
            if (!mark.ReplacesWithText || mark == replaced)
                continue;
            TextObject text = GetWidest(run.Skip(i).Take(next - i));
            replaced = mark;
            if (text.Mark!.Reversed is null)
            {
                AddTurned(text, box, text.Matrix * formMatrix);
                continue;
            }

            int first = _lineGlyphs.Count;
            AddReplacement(text, box, text.Matrix * formMatrix, isReversed: true);
            _lineGlyphs.Reverse(first, _lineGlyphs.Count - first);
            _lineText.Reverse(first, _lineText.Count - first);
        }
    }

    private ReplacementState GetReplacementState(TextObject text)
    {
        if (text.Mark?.Replacing is not { } mark)
            return ReplacementState.None;
        if (_previous?.Mark?.Replacing == mark)
            return ReplacementState.IsDone;
        if (mark.ActualText!.Length == 0)
            return ReplacementState.None;
        return mark.ReplacesWithText ? ReplacementState.IsDue : ReplacementState.IsDone;
    }

    // Adds what the file says in place of some texts as it would be seen. PDFium takes it as it is read.
    private void AddTurned(TextObject text, in ContentBox box, in Matrix3x2 matrix)
    {
        string replacement = text.Mark!.Replacing!.ActualText!;
        _work.Charge((long)replacement.Length * BytesPerGlyph);
        char[] letters = replacement.ToCharArray();
        foreach (ref char letter in letters.AsSpan())
            letter = letter is < ' ' or (>= '\u007F' and <= '\u009F') or '\u2028' or '\u2029' ? ' ' : letter;
        var paragraph = BidiParagraph.Create(letters, BidiDirection.Auto, _cancellationToken);
        float step = box.Width / letters.Length,
            left = box.Left;
        foreach (BidiRun run in paragraph.GetVisualRuns(0, letters.Length))
        {
            for (int i = 0, length; i < run.Length; i += length)
            {
                ReadOnlySpan<char> rest = letters.AsSpan(run.Start + (run.IsRightToLeft ? 0 : i), run.Length - i);
                Rune rune;
                if (run.IsRightToLeft)
                    Rune.DecodeLastFromUtf16(rest, out rune, out length);
                else
                    Rune.DecodeFromUtf16(rest, out rune, out length);
                int value = run.IsRightToLeft && BidiParagraph.TryGetMirror(rune.Value, out int mirror) ? mirror : rune.Value;
                ContentBox place = box with { Left = left, Right = left += step * length };
                if (value is >= 0xFFFD and <= 0xFFFF)
                    continue;
                _lineText.Add(value);
                _lineGlyphs.Add(
                    new PageGlyph(GlyphKind.Replacement, PageGlyph.NoCode, value, text.Position, place, matrix, text)
                    {
                        IsTurned = true,
                    }
                );
            }
        }
    }

    private bool AddReplacement(TextObject text, in Matrix3x2 matrix)
    {
        string replacement = text.Mark!.Replacing!.ActualText!;
        bool isReversed =
            RunsToLeft(text)
            || IsLigature(text, replacement)
            || (_previous is not null && RunsToLeft(_previous) && new BidiSegments(ToCodePoints(replacement)).RunsToLeft);
        AddReplacement(text, text.Box, matrix, isReversed);
        return isReversed;
    }

    private void AddReplacement(TextObject text, in ContentBox box, in Matrix3x2 matrix, bool isReversed)
    {
        string replacement = text.Mark!.Replacing!.ActualText!;
        float step = box.Width / replacement.Length;
        ContentBox first = isReversed ? box with { Left = box.Right - step } : box with { Right = box.Left + step };
        if (isReversed)
            step = -step;
        _work.Charge((long)replacement.Length * BytesPerGlyph);
        int at = 0;
        foreach (Rune rune in replacement.EnumerateRunes())
        {
            float moved = at * step;
            at += rune.Utf16SequenceLength;
            int value = rune.Value is < 0x20 or 0x7F or 0x80 ? ' ' : rune.Value;
            if (value is >= 0xFFFD and <= 0xFFFF)
                continue;
            ContentBox place = first with { Left = first.Left + moved, Right = first.Right + moved };
            _lineText.Add(value);
            _lineGlyphs.Add(new PageGlyph(GlyphKind.Replacement, PageGlyph.NoCode, value, text.Position, place, matrix, text));
        }
    }

    // PDFium takes the letters of a glyph as if each were shown, from the left. One that stands alone is nearly always a lam with an
    // alef, which is a word.
    private static bool IsLigature(TextObject text, string letters) =>
        text.Codes.Length == 1
        && letters.Length > 1
        && letters.EnumerateRunes().All(letter => UnicodeProperties.GetBidiClass(letter.Value) is BidiClass.R or BidiClass.AL);

    private static bool RunsToLeft(TextObject text)
    {
        var values = new List<int>(text.Codes.Length);
        foreach (uint code in text.Codes)
        {
            if (GetFirst(text.Font, code) is not 0 and int value)
                values.Add(value);
        }

        return new BidiSegments(values).RunsToLeft;
    }

    private static List<int> ToCodePoints(string text) => [.. text.EnumerateRunes().Select(rune => rune.Value)];

    // The first character of a code, or the code when the font does not say.
    private static int GetFirst(PdfFont font, uint code) =>
        font.GetText(code) is { Length: > 0 } text && Rune.GetRuneAt(Clean(text), 0) is { Value: not 0 } rune
            ? rune.Value
            : (int)Math.Min(code, int.MaxValue);

    private static string Clean(string text) =>
        char.IsSurrogate(text[0]) && (text.Length < 2 || !char.IsSurrogatePair(text[0], text[1])) ? "\uFFFD" : text;

    private Direction GetDirection(TextObject text)
    {
        if (text.Codes.Length <= 1)
            return _direction;
        Vector2 way = Vector2.Abs(
            Vector2.Transform(text.GetOrigin(text.Codes.Length - 1), text.Matrix)
                - Vector2.Transform(text.GetOrigin(0), text.Matrix)
        );
        if (way is { X: <= 0.0001f, Y: <= 0.0001f })
            return Direction.Unknown;
        const float FiveDegrees = 0.0872f;
        way = Vector2.Normalize(way);
        bool isSteep = way.X <= FiveDegrees;
        if (way.Y <= FiveDegrees)
            return isSteep ? _direction : Direction.Horizontal;
        return isSteep ? Direction.Vertical : _direction;
    }

    private static bool IsHyphenCharacter(int value) => value is 0x2D or 0xAD;

    // Whether the text so far ends with a hyphen that breaks a word which goes on.
    private bool EndsWithHyphen(int next)
    {
        List<int> text = _lineText.Count > 0 ? _lineText : _text;
        int at = text.Count - 1;
        if (at < 0)
            return false;
        while (at > 0 && text[at] == ' ')
            at--;
        if (!IsHyphenCharacter(text[at]))
            return false;
        if (at > 0 && IsLetter(text[at - 1]) && (IsLetter(next) || IsDigit(next)))
            return true;
        PageGlyph last = GetLast()!.Value;
        return last.Kind is GlyphKind.Piece or GlyphKind.Replacement && IsHyphenCharacter(last.Value);

        static bool IsLetter(int value) => Rune.TryCreate(value, out Rune rune) && Rune.IsLetter(rune);
        static bool IsDigit(int value) => Rune.TryCreate(value, out Rune rune) && Rune.IsDigit(rune);
    }

    private PageGlyph? GetLast() =>
        _lineGlyphs.Count > 0 ? _lineGlyphs[^1]
        : _glyphs.Count > 0 ? _glyphs[^1]
        : null;

    // What the distance between the last text and the next one stands for.
    private Between FindBetween(TextObject text, in Matrix3x2 formMatrix)
    {
        TextObject previous = _previous = GetLast()?.Text ?? _previous!;
        Direction direction = GetDirection(text);
        if (direction == Direction.Unknown)
            direction = GetDirection(previous);
        int first = GetFirst(text.Font, text.Codes[0]);
        bool isNewLine = direction switch
        {
            Direction.Horizontal => IsBelow(text.Box, previous.Box),
            Direction.Vertical => IsBeside(text, previous),
            _ => false,
        };
        if (isNewLine)
            return EndsWithHyphen(first) ? Between.Hyphen : Between.LineBreak;

        Vector2 last = previous.GetOrigin(previous.Codes.Length - 1);
        int previousUnits = GetWidth(previous.Codes[^1], previous.Font),
            units = GetWidth(text.Codes[0], text.Font);
        float previousWidth = Math.Abs(previousUnits * previous.Size / 1000),
            width = Math.Abs(units * text.Size / 1000),
            threshold = Math.Max(previousWidth, width) / 4;
        Matrix3x2 toPrevious = Invert(previous.Matrix * _previousMatrix);
        Vector2 position = Vector2.Transform(Vector2.Transform(text.Position, formMatrix), toPrevious);
        if (previousWidth < width)
            threshold *= PdfMatrix.GetScale(toPrevious);
        if (direction == Direction.Horizontal && IsOnNewLine(text, previous, position, threshold))
            return EndsWithHyphen(first) ? Between.Hyphen : Between.LineBreak;

        if (text.Codes.Length == 1 && IsHyphenCharacter(first) && EndsWithHyphen(first))
            return Between.Hyphen;
        if (first == ' ' || previous.Font.GetText(previous.Codes[^1]).EndsWith(' '))
            return Between.Nothing;

        float gap = Normalize(Math.Max(previousUnits, units), 400, 700, 800);
        gap *=
            previousUnits >= units
                ? Math.Abs(previous.Size)
                : Math.Abs(text.Size) * PdfMatrix.GetScale(text.Matrix * formMatrix) * PdfMatrix.GetScale(toPrevious);
        gap /= 1000;
        if (gap is (< 1.4881f and > 1.4879f) or (< 1.39001f and > 1.38999f))
            gap *= 1.5f;
        return IsGap(position.X, last.X, width, previousWidth, gap) ? Between.Blank : Between.Nothing;
    }

    private static bool IsBelow(in ContentBox box, in ContentBox previous) =>
        box.Height > 4.5 && previous.Height > 4.5 && Math.Max(box.Bottom, previous.Bottom) >= Math.Min(box.Top, previous.Top);

    private bool IsBeside(TextObject text, TextObject previous) =>
        text.Box.Width > text.Size * 0.1f
        && previous.Box.Width > previous.Size * 0.1f
        && Math.Min(text.Box.Right, _lineBox.Right) <= Math.Max(text.Box.Left, _lineBox.Left);

    private bool IsOnNewLine(TextObject text, TextObject previous, Vector2 position, float threshold)
    {
        ContentBox box = previous.Box;
        bool isAway =
            (box.IsEmpty && box.Height > 5)
            || (
                (position.Y > threshold * 2 || position.Y < threshold * -3)
                && (Math.Abs(position.Y) >= 1 || Math.Abs(position.Y) > Math.Abs(position.X))
            );
        if (!isAway || previous.Codes.Length <= 1)
            return isAway;
        bool isUpright =
            _display.M11 > 0.9
            && _display.M12 < 0.1
            && _display.M21 < 0.1
            && _display.M22 < -0.9
            && previous.Matrix.M12 < 0.1
            && previous.Matrix.M21 < 0.1;
        return !isUpright
            || previous.GetOrigin(previous.Codes.Length - 1).X <= previous.GetOrigin(0).X
            || !(IsWithin(text.Position, box) || IsWithin(previous.Position, text.Box));

        static bool IsWithin(Vector2 point, in ContentBox line) =>
            point.X is >= 0 and <= 1000 && point.Y >= line.Bottom && point.Y <= line.Top;
    }

    private static float Normalize(float threshold, int first, int second, int third) =>
        threshold
        / (
            threshold < first ? 2
            : threshold < second ? 4
            : threshold < third ? 5
            : 6
        );

    private static bool IsGap(float position, float last, float width, float lastWidth, float threshold)
    {
        if (Math.Abs(last + lastWidth - position) <= threshold)
            return false;
        float most = threshold + lastWidth,
            moved = position - last;
        return Math.Abs(moved) > most || moved > width + lastWidth;
    }

    private bool Add(Between between, TextObject text, in Matrix3x2 formMatrix)
    {
        switch (between)
        {
            case Between.Blank:
                AddGenerated(' ', _lineGlyphs, _lineText, formMatrix);
                break;
            case Between.LineBreak:
                CloseLine();
                if (_text.Count > 0)
                    AddGenerated('\n', _glyphs, _text, formMatrix);
                break;
            case Between.Hyphen:
                if (text.Codes.Length == 1 && IsHyphenCharacter(GetFirst(text.Font, text.Codes[0])))
                    return false;
                while (_lineText.Count > 0 && _lineText[^1] == ' ')
                {
                    _lineText.RemoveAt(_lineText.Count - 1);
                    _lineGlyphs.RemoveAt(_lineGlyphs.Count - 1);
                }

                if (_lineGlyphs.Count > 0)
                {
                    _lineGlyphs[^1] = _lineGlyphs[^1] with { Kind = GlyphKind.Hyphen, Value = 0x2 };
                    _lineText[^1] = PageGlyph.None;
                }

                break;
        }

        return true;
    }

    private void AddGenerated(int value, List<PageGlyph> glyphs, List<int> text, in Matrix3x2 formMatrix)
    {
        if (GetLast() is not { } last)
            return;
        float width = last is { Text: { } shown, Code: not PageGlyph.NoCode } ? GetWidth(last.Code, shown.Font) : 0;
        float size = last.Text?.Size ?? last.Box.Height;
        var origin = new Vector2(last.Origin.X + (width * (size == 0 ? 1 : size) / 1000), last.Origin.Y);
        var box = new ContentBox(origin.X, origin.Y, origin.X, origin.Y);
        text.Add(value);
        glyphs.Add(new PageGlyph(GlyphKind.Generated, PageGlyph.NoCode, value, origin, box, formMatrix, null));
    }

    private bool AddGlyphs(TextObject text, in Matrix3x2 matrix, in Matrix3x2 formMatrix)
    {
        const int CodesBetweenChecks = 1024;
        float usual = GetUsualSpacing(text, matrix);
        float sizeAcross = text.HorizontalSize;
        _work.Charge((long)text.Codes.Length * BytesPerGlyph);
        for (int i = 0; i < text.Codes.Length; i++)
        {
            if (i % CodesBetweenChecks == 0)
                _cancellationToken.ThrowIfCancellationRequested();
            uint code = text.Codes[i];
            Vector2 origin = text.GetOrigin(i);
            float spacing = -usual;
            if (i > 0 && text.Kernings[i - 1] is not 0 and float kerning)
            {
                List<int> before = _lineText.Count > 0 ? _lineText : _text;
                if (before.Count > 0 && before[^1] != ' ')
                    spacing -= sizeAcross * kerning / 1000;
            }

            if (
                spacing > 0
                && i > 0
                && GetBlankThreshold(text.Font, sizeAcross, code) is not 0 and float least
                && spacing >= least
            )
            {
                Vector2 at = Vector2.Transform(origin, matrix);
                _lineText.Add(' ');
                _lineGlyphs.Add(
                    new PageGlyph(
                        GlyphKind.Generated,
                        PageGlyph.NoCode,
                        ' ',
                        at,
                        new ContentBox(at.X, at.Y, at.X, at.Y),
                        formMatrix,
                        text
                    )
                );
            }

            AddGlyph(text, code, origin, matrix, isFirst: i == 0);
        }

        return matrix.GetDeterminant() < 0 && RunsToLeft(text);
    }

    private void AddGlyph(TextObject text, uint code, Vector2 origin, in Matrix3x2 matrix, bool isFirst)
    {
        const float OverlapShare = 0.07f;
        const int GlyphsToCompare = 7;
        string characters = text.Font.GetText(code);
        GlyphKind kind = characters.Length == 0 && code != 0 ? GlyphKind.Unmapped : GlyphKind.Shown;
        GlyphBox glyph = text.Font.GetBox(code);
        float size = text.Size / 1000;
        ContentBox box = new(
            (glyph.Left * size) + origin.X,
            (glyph.Bottom * size) + origin.Y,
            (glyph.Right * size) + origin.X,
            (glyph.Top * size) + origin.Y
        );
        if (Math.Abs(box.Height) < SmallSize)
            box = box with { Top = box.Bottom + size };
        if (Math.Abs(box.Width) < SmallSize)
            box = box with { Right = box.Left + text.GetAdvance(code) };
        var shown = new PageGlyph(kind, code, 0, Vector2.Transform(origin, matrix), box.Transform(matrix), matrix, text);
        if (characters.Length == 0 && code == 0)
        {
            _lineGlyphs.Add(shown);
            _lineText.Add(PageGlyph.None);
            return;
        }

        float near = Math.Abs(OverlapShare * text.Size * PdfMatrix.GetHorizontalScale(matrix));
        Span<PageGlyph> last = CollectionsMarshal.AsSpan(_lineGlyphs)[^Math.Min(_lineGlyphs.Count, GlyphsToCompare)..];
        foreach (ref PageGlyph other in last)
        {
            if (other.Code != code || other.Text?.Font != text.Font)
                continue;
            Vector2 apart = Vector2.Abs(other.Origin - shown.Origin);
            if (!(apart.X < near && apart.Y < near))
                continue;
            // The same glyph again, to make it bold; the blank before it is of no use.
            if (isFirst && _lineText[^1] == ' ')
            {
                _lineText.RemoveAt(_lineText.Count - 1);
                _lineGlyphs.RemoveAt(_lineGlyphs.Count - 1);
            }

            return;
        }

        if (characters.Length == 0)
        {
            AddValue(shown, (int)Math.Min(code, PageGlyph.None));
            return;
        }

        _work.Charge((long)(characters.Length - 1) * BytesPerGlyph);
        int first = _lineGlyphs.Count;
        foreach (Rune rune in characters.EnumerateRunes())
            AddValue(shown, rune.Value);
        if (shown.IsReversed || (matrix.GetDeterminant() > 0 && IsLigature(text, characters)))
        {
            _lineGlyphs.Reverse(first, _lineGlyphs.Count - first);
            _lineText.Reverse(first, _lineText.Count - first);
        }
    }

    private void AddValue(in PageGlyph glyph, int value)
    {
        _lineText.Add(value == 0 ? PageGlyph.None : value);
        _lineGlyphs.Add(glyph with { Value = value });
    }

    // How much of the distances between characters is only the text's own spacing.
    private static float GetUsualSpacing(TextObject text, in Matrix3x2 matrix)
    {
        float spacing = text.Style.CharacterSpacing,
            scale = PdfMatrix.GetScale(matrix);
        float outside = Math.Abs(spacing) > 0.001f ? -spacing * scale : 0;
        if (spacing == 0 || text.Codes.Length < 2)
            return outside;
        bool hasKerning = false;
        float least = spacing * scale;
        foreach (float kerning in text.Kernings)
        {
            if (kerning == 0)
                continue;
            hasKerning = true;
            least = Math.Min(least, (spacing * scale) - (text.HorizontalSize * kerning / 1000));
        }

        return outside + (least < 0 || (hasKerning && text.Codes.Length == 2) ? 0 : least);
    }

    // From which distance on a gap is a blank.
    private static float GetBlankThreshold(PdfFont font, float size, uint code)
    {
        float threshold = font.FindSpace() is { } space ? size * font.GetWidth(space) / 1000 : 0;
        threshold = threshold > size / 3 ? 0 : threshold / 2;
        return threshold != 0 ? threshold : size * Normalize(GetWidth(code, font), 300, 500, 700) / 1000;
    }

    // Turns what runs to the left into the order it is read in, and moves the line to the page's text.
    private void CloseLine()
    {
        if (_lineGlyphs.Count == 0)
            return;
        RemoveDoubleBlanks();
        var segments = new BidiSegments(_lineText, _lineGlyphs);
        foreach ((int start, int count, bool runsToLeft) in segments.GetReadingOrder(_runsToLeft || segments.RunsToLeft))
        {
            bool isBackwards = runsToLeft && !IsInOrder(_lineGlyphs[start]);
            for (int i = 0; i < count; i++)
                Add(isBackwards ? start + count - 1 - i : start + i, runsToLeft);
        }

        _lineGlyphs.Clear();
        _lineText.Clear();
    }

    // PDFium leaves a run as it is that begins with what the file says in place of glyphs.
    private static bool IsInOrder(in PageGlyph first) =>
        first is { Kind: GlyphKind.Replacement, IsReversed: false, IsTurned: false, Text: { } text }
        && !IsLigature(text, text.Mark!.Replacing!.ActualText!);

    private void RemoveDoubleBlanks()
    {
        int kept = 0;
        for (int i = 0; i < _lineText.Count; i++)
        {
            if (_lineText[i] == ' ' && i > 0 && _lineText[i - 1] == ' ')
                continue;
            _lineText[kept] = _lineText[i];
            _lineGlyphs[kept++] = _lineGlyphs[i];
        }

        _lineText.RemoveRange(kept, _lineText.Count - kept);
        _lineGlyphs.RemoveRange(kept, _lineGlyphs.Count - kept);
    }

    private void Add(int index, bool runsToLeft)
    {
        PageGlyph glyph = _lineGlyphs[index];
        if (!glyph.IsText)
        {
            _glyphs.Add(glyph);
            return;
        }

        int value = _lineText[index];
        if (runsToLeft && !glyph.IsReversed && BidiParagraph.TryGetMirror(value, out int mirror))
            value = mirror;
        if (PresentationForms.Find(value, runsToLeft) is { } letters)
        {
            foreach (char letter in letters)
            {
                _text.Add(letter);
                _glyphs.Add(glyph with { Kind = GlyphKind.Piece, Value = letter });
            }

            return;
        }

        _text.Add(value);
        _glyphs.Add(runsToLeft ? glyph with { Value = value } : glyph);
    }

    /// <summary>A text and where it is on the page.</summary>
    /// <param name="Text">The text.</param>
    /// <param name="Matrix">From the space of its content to the page's.</param>
    /// <param name="Position">Where it begins when the page is shown, down from the top.</param>
    /// <param name="Run">All the texts of a run from right to left that are one for the page, or null.</param>
    private readonly record struct PlacedText(TextObject Text, Matrix3x2 Matrix, Vector2 Position, List<TextObject>? Run);
}

internal enum BidiSide
{
    Neutral,
    Left,
    LeftWeak,
    Right,
}

/// <summary>The runs of a line whose characters are of one side.</summary>
internal sealed class BidiSegments
{
    private readonly List<int> _text;
    private readonly List<PageGlyph>? _glyphs;
    private readonly bool _hasRight;

    /// <param name="text">The characters of a line.</param>
    /// <param name="glyphs">What they come from, which may say their side, or null.</param>
    internal BidiSegments(List<int> text, List<PageGlyph>? glyphs = null)
    {
        (_text, _glyphs) = (text, glyphs);
        int right = 0;
        for (int i = 0; i < text.Count; i++)
        {
            BidiSide side = IsLooseSign(i) ? BidiSide.Neutral : GetSide(text[i]);
            if (side == BidiSide.LeftWeak && glyphs?[i].IsReversed == true)
                side = BidiSide.Right;
            if (Items.Count > 0 && Items[^1].Side == side && (side != BidiSide.LeftWeak || IsMark(i) == IsMark(i - 1)))
            {
                Items[^1] = Items[^1] with { Count = Items[^1].Count + 1 };
                continue;
            }

            Items.Add((i, 1, side));
            _hasRight |= side == BidiSide.Right;
            right +=
                side == BidiSide.Right ? 1
                : side == BidiSide.Left ? -1
                : 0;
        }

        RunsToLeft = right > 0;
    }

    private List<(int Start, int Count, BidiSide Side)> Items { get; } = [];

    /// <summary>Whether more runs go to the left than to the right.</summary>
    internal bool RunsToLeft { get; }

    /// <summary>The runs in the order they are read, and whether each is read from the right.</summary>
    /// <param name="isRight">Whether the line is.</param>
    /// <remarks>
    /// PDFium reads the runs one after the other from the line's start. Here those of the other side stay together with what is
    /// between them, as the bidirectional algorithm shows them (UAX #9, N1 and N2): the words of a phrase keep their order.
    /// </remarks>
    internal IEnumerable<(int Start, int Count, bool RunsToLeft)> GetReadingOrder(bool isRight)
    {
        BidiSide line = isRight ? BidiSide.Right : BidiSide.Left,
            other = isRight ? BidiSide.Left : BidiSide.Right;
        var phrases = new List<(int First, int Last, bool IsOther)>();
        for (int i = 0; i < Items.Count; i++)
        {
            // Marks are seen with their letter: on its left from right to left, and on its right otherwise. Digits that touch a word
            // from left to right are seen in its order.
            bool opens = other == BidiSide.Right ? IsMarks(i) : IsNumber(i);
            int last = opens && i + 1 < Items.Count ? i + 1 : i;
            bool isOther = Items[last].Side == other;
            if (isOther)
            {
                for (int next = last + 1; next < Items.Count && Items[next].Side != line; next++)
                {
                    if (Items[next].Side == other)
                        last = next;
                }

                if (other == BidiSide.Left && last + 1 < Items.Count && (IsMarks(last + 1) || IsNumber(last + 1)))
                    last++;
                while (
                    other == BidiSide.Left
                    && last + 2 < Items.Count
                    && IsNumber(last + 2)
                    && (IsSign(last + 1) || IsOneText(last, last + 2))
                )
                    last += 2;
            }
            else
            {
                last = i;
            }

            phrases.Add((i, last, isOther));
            i = last;
        }

        if (isRight)
            phrases.Reverse();
        foreach ((int first, int last, bool isOther) in phrases)
        {
            // PDFium takes what ends a line after a run from the right as a part of that run.
            bool isEnd = !isRight && first == Items.Count - 1 && first > 0 && Items[first - 1].Side == BidiSide.Right,
                isBackwards = isOther ? !isRight : isRight || isEnd;
            for (int i = first; i <= last; i++)
            {
                (int start, int count, BidiSide side) = Items[isOther && !isRight ? first + last - i : i];
                yield return (start, count, isBackwards && side is (BidiSide.Right or BidiSide.Neutral));
            }
        }

        bool IsMarks(int item) => Items[item].Side == BidiSide.LeftWeak && IsMark(Items[item].Start);

        // As in an address that ends with a number.
        bool IsSign(int item) => Items[item] is { Side: BidiSide.Neutral, Count: 1 } && !IsBlank(Items[item].Start);

        // A number behind a word and a blank can be before it or behind it as it is read: programs show what runs one way at once.
        bool IsOneText(int item, int next) =>
            _glyphs is not null
            && _glyphs[Items[next].Start].Text is { } text
            && _glyphs[Items[item].Start + Items[item].Count - 1].Text == text;

        bool IsNumber(int item) => _hasRight && Items[item].Side == BidiSide.LeftWeak && IsDigit(Items[item].Start);
    }

    // PDFium takes stops, commas and signs for a part of the digits or the mark beside them; they are one only between two digits
    // (UAX #9, W4 and W6). A sign that stands alone in front of a number is seen there because it is the number's.
    private bool IsLooseSign(int index) =>
        ClassOf(index) switch
        {
            BidiClass.CS => !(IsDigit(index - 1) && IsDigit(index + 1)),
            BidiClass.ES => !(IsDigit(index + 1) && (index == 0 || IsDigit(index - 1) || IsBlank(index - 1))),
            _ => false,
        };

    private bool IsMark(int index) => ClassOf(index) == BidiClass.NSM;

    private bool IsBlank(int index) => ClassOf(index) is BidiClass.WS or BidiClass.S or BidiClass.B;

    private bool IsDigit(int index) => ClassOf(index) is BidiClass.EN or BidiClass.AN;

    private BidiClass ClassOf(int index) =>
        index >= 0 && index < _text.Count && _text[index] is >= 0 and <= 0x10FFFF and int value
            ? UnicodeProperties.GetBidiClass(value)
            : BidiClass.ON;

    private static BidiSide GetSide(int value) =>
        value is >= 0 and <= 0x10FFFF
            ? UnicodeProperties.GetBidiClass(value) switch
            {
                BidiClass.L => BidiSide.Left,
                BidiClass.R or BidiClass.AL => BidiSide.Right,
                BidiClass.AN or BidiClass.EN or BidiClass.NSM or BidiClass.CS or BidiClass.ES or BidiClass.ET or BidiClass.BN =>
                    BidiSide.LeftWeak,
                _ => BidiSide.Neutral,
            }
            : BidiSide.Neutral;
}
