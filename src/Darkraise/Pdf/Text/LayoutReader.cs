using System.Numerics;
using System.Text;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Fonts;
using Darkraise.Pdf.Objects;
using Darkraise.Text.Unicode;

namespace Darkraise.Pdf.Text;

/// <summary>Finds the words, lines and blocks of a page and the order they are read in.</summary>
/// <remarks>
/// Texts of each direction are laid out by themselves, in a frame where they run to the right. Words side by side make a
/// piece of a line. A region of the page is cut into columns where a gap runs down all of it, unless the pieces on both sides
/// are the short cells of one table, and into the parts above each other where some have columns and others have none.
/// </remarks>
internal sealed class LayoutReader
{
    // In sizes of the font.
    private const float PieceGap = 1.2f;
    private const float ColumnGap = 0.7f;
    private const float RowGap = 2.5f;
    private const float SameBaseline = 0.2f;
    private const float LineDistance = 1.75f;

    private const int MaxDepth = 48;
    private const int BytesPerPiece = 8;
    private const int CellLength = 15;

    private readonly IReadOnlyList<PageGlyph> _glyphs;
    private readonly IReadOnlyList<PdfCharacter> _characters;
    private readonly PdfWork _work;
    private readonly CancellationToken _cancellationToken;
    private readonly List<PdfTextBlock> _blocks = [];

    private LayoutReader(
        IReadOnlyList<PageGlyph> glyphs,
        IReadOnlyList<PdfCharacter> characters,
        PdfWork work,
        CancellationToken cancellationToken
    )
    {
        _cancellationToken = cancellationToken;
        _glyphs = glyphs;
        _characters = characters;
        _work = work;
    }

    internal static IReadOnlyList<PdfTextBlock> Read(
        IReadOnlyList<PageGlyph> glyphs,
        IReadOnlyList<PdfCharacter> characters,
        PdfWork work,
        CancellationToken cancellationToken
    )
    {
        var reader = new LayoutReader(glyphs, characters, work, cancellationToken);
        // The direction of most of the page is read first.
        foreach (
            IGrouping<int, Word> direction in reader
                .FindWords()
                .GroupBy(word => word.Angle)
                .OrderByDescending(group => group.Sum(word => word.Count))
        )
            reader.Layout(reader.FindPieces(direction), 0);
        return reader._blocks.AsReadOnly();
    }

    private static int GetAngle(in PageGlyph glyph)
    {
        const int Tolerance = 5;
        Matrix3x2 matrix = glyph.Matrix;
        Vector2 way = glyph.Text!.Font.IsVertical ? -new Vector2(matrix.M21, matrix.M22) : new Vector2(matrix.M11, matrix.M12);
        if (glyph.Text.Size < 0)
            way = -way;
        double degrees = Math.Atan2(way.Y, way.X) * 180 / Math.PI;
        if (!double.IsFinite(degrees))
            return 0;
        int angle = ((int)Math.Round(degrees) + 360) % 360,
            quarter = (angle + 45) / 90 * 90;
        return Math.Abs(angle - quarter) <= Tolerance ? quarter % 360 : angle;
    }

    private List<Word> FindWords()
    {
        var words = new List<Word>();
        int first = -1;
        for (int i = 0; i <= _glyphs.Count; i++)
        {
            bool isBlank = i == _glyphs.Count || _glyphs[i].Text is null || Rune.IsWhiteSpace(_characters[i].Value);
            if (first >= 0 && (isBlank || _glyphs[i - 1].Kind == GlyphKind.Hyphen || IsElsewhere(_glyphs[i - 1], _glyphs[i])))
            {
                words.Add(CreateWord(first, i));
                first = -1;
            }

            if (first < 0 && !isBlank)
                first = i;
        }

        return words;
    }

    // A jump that no blank stands for, from one text to another.
    private static bool IsElsewhere(in PageGlyph glyph, in PageGlyph next)
    {
        if (glyph.Text == next.Text)
            return false;
        if (GetAngle(glyph) != GetAngle(next))
            return true;
        var way = Vector2.TransformNormal(Vector2.UnitY, next.Matrix);
        float length = way.Length();
        if (!(length > 0) || next.Text!.Font.IsVertical)
            return false;
        float size = Math.Min(GetSize(glyph), GetSize(next));
        return Math.Abs(Vector2.Dot(next.Origin - glyph.Origin, way / length)) > size * 0.7f;
    }

    private static float GetSize(in PageGlyph glyph) => Math.Abs(glyph.Text!.Size) * PdfMatrix.GetVerticalScale(glyph.Matrix);

    private Word CreateWord(int first, int end)
    {
        const float Descent = 0.2f;
        const float Ascent = 0.7f;
        int angle = GetAngle(_glyphs[first]);
        (float sin, float cos) = MathF.SinCos(angle * MathF.PI / 180);
        float start = float.MaxValue,
            stop = float.MinValue,
            size = 0,
            baseline = 0;
        for (int i = first; i < end; i++)
        {
            PageGlyph glyph = _glyphs[i];
            ContentBox box = glyph.GetFullBox();
            var middle = new Vector2((box.Left + box.Right) / 2, (box.Bottom + box.Top) / 2);
            float half = ((Math.Abs(cos) * box.Width) + (Math.Abs(sin) * box.Height)) / 2,
                at = (middle.X * cos) + (middle.Y * sin);
            start = Math.Min(start, at - half);
            stop = Math.Max(stop, at + half);
            if (GetSize(glyph) is var own && own > size)
            {
                size = own;
                baseline = glyph.Text!.Font.IsVertical
                    ? (middle.Y * cos) - (middle.X * sin) - (own * (0.5f - Descent))
                    : (glyph.Origin.Y * cos) - (glyph.Origin.X * sin);
            }
        }

        _work.Charge(end - first);
        size = Math.Max(size, 0.01f);
        return new Word(first, end - first, angle, new Span(start, stop), baseline, size)
        {
            Row = new Span(baseline - (Descent * size), baseline + (Ascent * size)),
            Side = GetSide(first, end),
        };
    }

    // Words that follow each other in the file side by side make a piece, and so do such pieces.
    private List<Piece> FindPieces(IEnumerable<Word> words)
    {
        var pieces = new List<Piece>();
        foreach (Word word in words)
        {
            if (pieces.Count > 0 && pieces[^1].IsBeside(word.Column, word.Row, word.Size))
                pieces[^1].Append(word);
            else
                pieces.Add(new Piece(word));
        }

        // From the top down, each with those before it that reach down to it.
        pieces.Sort((a, b) => b.Row.End.CompareTo(a.Row.End));
        var joined = new List<Piece>();
        var open = new List<Piece>();
        foreach (Piece piece in pieces)
        {
            Charge(open.Count);
            open.RemoveAll(other => other.Row.Start >= piece.Row.End);
            if (open.Find(other => other.IsBeside(piece.Column, piece.Row, piece.Size)) is { } beside)
            {
                beside.Join(piece);
                continue;
            }

            joined.Add(piece);
            open.Add(piece);
        }

        return joined;
    }

    private void Charge(long pieces)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        _work.Charge(BytesPerPiece * pieces);
    }

    private void Layout(List<Piece> pieces, int depth)
    {
        Charge(pieces.Count);
        if (pieces.Count < 2 || depth == MaxDepth)
        {
            AddLines(pieces);
            return;
        }

        List<Span> gaps = FindColumnGaps(pieces);
        foreach (Span gap in gaps.OrderByDescending(gap => gap.Length))
        {
            Charge(pieces.Count);
            var before = pieces.Where(piece => piece.Column.Start < gap.End).ToList();
            var after = pieces.Where(piece => piece.Column.Start >= gap.End).ToList();
            if (!AreSideBySide(before, after) || AreCells(before, after))
                continue;
            if (pieces.Sum(piece => piece.Side) < 0)
                (before, after) = (after, before);
            Layout(before, depth + 1);
            Layout(after, depth + 1);
            return;
        }

        if (gaps.Count > 0 && gaps.Exists(gap => HasBothSides(pieces, gap)))
        {
            AddLines(pieces);
            return;
        }

        List<List<Piece>> strips = FindStrips(pieces);
        if (strips.Count == 1)
        {
            AddLines(pieces);
            return;
        }

        AddStrips(strips, depth);
    }

    // The gaps that run down through all of the pieces.
    private static List<Span> FindColumnGaps(List<Piece> pieces)
    {
        float least = pieces.Select(piece => piece.Size).Order().ElementAt(pieces.Count / 2) * ColumnGap;
        var gaps = new List<Span>();
        float end = float.MaxValue;
        foreach (Piece piece in pieces.OrderBy(piece => piece.Column.Start))
        {
            if (end != float.MaxValue && piece.Column.Start - end >= least)
                gaps.Add(new Span(end, piece.Column.Start));
            end = end == float.MaxValue ? piece.Column.End : Math.Max(end, piece.Column.End);
        }

        return gaps;
    }

    private bool HasBothSides(List<Piece> pieces, Span gap)
    {
        Charge(pieces.Count);
        return AreSideBySide(
            [.. pieces.Where(piece => piece.Column.Start < gap.End)],
            [.. pieces.Where(piece => piece.Column.Start >= gap.End)]
        );
    }

    // Whether any of the rows of one side is as high as one of the other's.
    private static bool AreSideBySide(List<Piece> before, List<Piece> after)
    {
        List<Piece> left = [.. before.OrderByDescending(piece => piece.Baseline)],
            right = [.. after.OrderByDescending(piece => piece.Baseline)];
        for (int i = 0, j = 0; i < left.Count && j < right.Count; )
        {
            if (left[i].Row.Overlaps(right[j].Row))
                return true;
            if (left[i].Baseline > right[j].Baseline)
                i++;
            else
                j++;
        }

        return false;
    }

    // Cells of a table are short and stand on the same lines on both sides.
    private static bool AreCells(List<Piece> before, List<Piece> after)
    {
        const float RowsInCommon = 0.8f;
        if (Math.Min(before.Average(piece => piece.Length), after.Average(piece => piece.Length)) > CellLength)
            return false;
        List<Piece> few = before.Count <= after.Count ? before : after,
            many = few == before ? after : before;
        float[] baselines = [.. many.Select(piece => piece.Baseline).Order()];
        int common = few.Count(piece =>
        {
            float tolerance = piece.Size * SameBaseline;
            int at = Array.BinarySearch(baselines, piece.Baseline - tolerance);
            at = at < 0 ? ~at : at;
            return at < baselines.Length && baselines[at] <= piece.Baseline + tolerance;
        });
        return common >= few.Count * RowsInCommon;
    }

    // The pieces between gaps that run across all of the region, from the top down.
    private static List<List<Piece>> FindStrips(List<Piece> pieces)
    {
        var strips = new List<List<Piece>>();
        float bottom = float.MinValue;
        foreach (Piece piece in pieces.OrderByDescending(piece => piece.Row.End))
        {
            if (strips.Count == 0 || piece.Row.End <= bottom)
            {
                strips.Add([]);
                bottom = float.MaxValue;
            }

            strips[^1].Add(piece);
            bottom = Math.Min(bottom, piece.Row.Start);
        }

        return strips;
    }

    // Strips that have a gap in common are columns, with those around them that leave it free.
    private void AddStrips(List<List<Piece>> strips, int depth)
    {
        var plain = new List<List<Piece>>();
        for (int i = 0; i < strips.Count; i++)
        {
            List<Span> gaps = [.. FindColumnGaps(strips[i]).Where(gap => HasBothSides(strips[i], gap))];
            if (gaps.Count == 0)
            {
                plain.Add(strips[i]);
                continue;
            }

            var region = new List<Piece>(strips[i]);
            while (i + 1 < strips.Count && KeepFree(gaps, strips[i + 1], region) is { Count: > 0 } free)
            {
                gaps = free;
                region.AddRange(strips[++i]);
            }

            while (plain.Count > 0 && KeepFree(gaps, plain[^1], region) is { Count: > 0 } free)
            {
                gaps = free;
                region.AddRange(plain[^1]);
                plain.RemoveAt(plain.Count - 1);
            }

            Flush();
            Layout(region, depth + 1);
        }

        Flush();

        void Flush()
        {
            AddLines([.. plain.SelectMany(strip => strip)]);
            plain.Clear();
        }
    }

    private List<Span> KeepFree(List<Span> gaps, List<Piece> strip, List<Piece> region)
    {
        Charge(region.Count + ((long)strip.Count * gaps.Count));
        float size = strip.Max(piece => piece.Size),
            top = strip.Max(piece => piece.Row.End),
            bottom = strip.Min(piece => piece.Row.Start),
            distance = Math.Max(region.Min(piece => piece.Row.Start) - top, bottom - region.Max(piece => piece.Row.End));
        if (distance > size * RowGap)
            return [];
        var free = new List<Span>();
        foreach (Span gap in gaps)
        {
            var rest = gap;
            foreach (Piece piece in strip)
            {
                if (piece.Column.Start >= rest.End || piece.Column.End <= rest.Start)
                    continue;
                // What reaches into the gap makes it narrower from its own side.
                rest =
                    piece.Column.Start <= rest.Start ? rest with { Start = piece.Column.End }
                    : piece.Column.End >= rest.End ? rest with { End = piece.Column.Start }
                    : default;
            }

            if (rest.Length >= size * ColumnGap)
                free.Add(rest);
        }

        return free;
    }

    // Pieces on one line are read along it, and lines that are near each other and of one size are a block.
    private void AddLines(List<Piece> pieces)
    {
        var lines = new List<Piece>();
        foreach (Piece piece in pieces.OrderByDescending(piece => piece.Baseline))
        {
            if (
                lines.Count > 0
                && Math.Abs(lines[^1].Baseline - piece.Baseline) <= Math.Min(lines[^1].Size, piece.Size) * SameBaseline
            )
                lines[^1].Join(piece);
            else
                lines.Add(piece);
        }

        var block = new List<Piece>();
        Span column = default;
        for (int i = 0; i < lines.Count; i++)
        {
            Piece line = lines[i];
            if (block.Count > 0 && (!IsNextLine(block, column, line) || (i + 1 < lines.Count && IsIndented(lines, i))))
            {
                AddBlock(block);
                block.Clear();
            }

            column = block.Count == 0 ? line.Column : column.Union(line.Column);
            block.Add(line);
        }

        if (block.Count > 0)
            AddBlock(block);
    }

    private static bool IsNextLine(List<Piece> block, Span column, Piece line)
    {
        const float SameDistance = 1.25f;
        const float SameSize = 1.2f;
        Piece last = block[^1];
        float distance = last.Baseline - line.Baseline,
            size = Math.Max(last.Size, line.Size);
        return size <= Math.Min(last.Size, line.Size) * SameSize
            && distance <= size * LineDistance
            && line.Column.Start < column.End
            && line.Column.End > column.Start
            && (block.Count < 2 || distance <= (block[^2].Baseline - last.Baseline) * SameDistance);
    }

    // A line that begins further in than its neighbours, after a sentence that ended, begins a paragraph. Without the
    // sentence it may as well belong to an item of a list or a program.
    private bool IsIndented(List<Piece> lines, int index)
    {
        const float SameStart = 0.3f;
        const float LeastIndent = 0.6f;
        const float MostIndent = 4;
        float size = lines[index].Size,
            before = lines[index - 1].Column.Start,
            indent = lines[index].Column.Start - before;
        return indent >= size * LeastIndent
            && indent <= size * MostIndent
            && Math.Abs(lines[index + 1].Column.Start - before) <= size * SameStart
            && EndsSentence(lines[index - 1].GetWords()[^1]);
    }

    private bool EndsSentence(Word word)
    {
        int at = word.First + word.Count - 1;
        while (at > word.First && _characters[at].Value.Value is '"' or '\'' or ')' or ']' or '\u2019' or '\u201D' or '\u00BB')
            at--;
        return _characters[at].Value.Value is '.' or '!' or '?' or ':' or '\u2026' or '\u3002' or '\uFF01' or '\uFF1F';
    }

    private void AddBlock(List<Piece> lines) => _blocks.Add(new PdfTextBlock([.. lines.Select(CreateLine)]));

    private PdfTextLine CreateLine(Piece line)
    {
        List<Word> words = line.GetWords();
        Word last = words[^1];
        return new PdfTextLine([.. words.Select(CreateWord)], _glyphs[last.First + last.Count - 1].Kind == GlyphKind.Hyphen);
    }

    private PdfTextWord CreateWord(Word word)
    {
        var text = new StringBuilder(word.Count);
        var boxes = new List<PdfRectangle>(word.Count);
        double size = 0;
        for (int i = word.First; i < word.First + word.Count; i++)
        {
            text.Append(_characters[i].Value.ToString());
            boxes.Add(_characters[i].Bounds);
            size = Math.Max(size, _characters[i].FontSize);
        }

        return new PdfTextWord(text.ToString(), PdfRectangle.Union(boxes), size, word.First, word.Count);
    }

    private int GetSide(int first, int end)
    {
        int side = 0;
        for (int i = first; i < end; i++)
        {
            side += UnicodeProperties.GetBidiClass(_characters[i].Value.Value) switch
            {
                BidiClass.L => 1,
                BidiClass.R or BidiClass.AL => -1,
                _ => 0,
            };
        }

        return side;
    }

    private readonly record struct Span(float Start, float End)
    {
        internal float Length => End - Start;

        /// <summary>Whether two have at least half of the shorter one in common.</summary>
        internal bool Overlaps(Span other) =>
            Math.Min(End, other.End) - Math.Max(Start, other.Start) >= Math.Min(Length, other.Length) / 2;

        internal Span Union(Span other) => new(Math.Min(Start, other.Start), Math.Max(End, other.End));
    }

    /// <summary>A word in the frame of its direction.</summary>
    /// <param name="First">Its first character.</param>
    /// <param name="Count">How many it has.</param>
    /// <param name="Angle">The direction in degrees.</param>
    /// <param name="Column">Where it is along its line.</param>
    /// <param name="Baseline">How high its line is.</param>
    /// <param name="Size">The size of its font.</param>
    private sealed record Word(int First, int Count, int Angle, Span Column, float Baseline, float Size)
    {
        /// <summary>From below its line to above it.</summary>
        internal Span Row { get; init; }

        /// <summary>Positive when most of it runs to the right, negative when most runs to the left.</summary>
        internal int Side { get; init; }
    }

    /// <summary>Words of a line side by side.</summary>
    private sealed class Piece(Word word)
    {
        // The words of a run follow each other in the file, which has them in the order they are read.
        private readonly List<List<Word>> _runs =
        [
            [word],
        ];

        internal Span Column { get; private set; } = word.Column;

        internal Span Row { get; private set; } = word.Row;

        internal float Baseline { get; private set; } = word.Baseline;

        internal float Size { get; private set; } = word.Size;

        /// <summary>How many characters it has.</summary>
        internal int Length { get; private set; } = word.Count;

        /// <summary>Positive when most of it runs to the right, negative when most runs to the left.</summary>
        internal int Side { get; private set; } = word.Side;

        internal bool IsBeside(Span column, Span row, float size) =>
            Row.Overlaps(row)
            && Math.Max(Column.Start - column.End, column.Start - Column.End) <= Math.Max(Size, size) * PieceGap;

        /// <summary>Adds the word that follows in the file.</summary>
        internal void Append(Word word)
        {
            if (Side >= 0 && word.Side >= 0 && word.Column.Start < _runs[^1][^1].Column.Start)
                _runs.Add([]);
            _runs[^1].Add(word);
            Include(new Piece(word));
        }

        internal void Join(Piece other)
        {
            _runs.AddRange(other._runs);
            Include(other);
        }

        internal List<Word> GetWords() =>
            Side >= 0
                ? [.. _runs.OrderBy(run => run[0].Column.Start).SelectMany(run => run)]
                : [.. _runs.OrderByDescending(run => run[0].Column.End).SelectMany(run => run)];

        private void Include(Piece other)
        {
            Column = Column.Union(other.Column);
            Length += other.Length;
            Side += other.Side;
            if (other.Size > Size)
                (Row, Baseline, Size) = (other.Row, other.Baseline, other.Size);
        }
    }
}
