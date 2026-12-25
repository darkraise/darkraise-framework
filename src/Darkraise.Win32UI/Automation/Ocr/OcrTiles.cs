using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>
/// Reads a large picture in overlapping tiles and joins what they hold into lines. A word stands whole in at least one tile
/// unless it is wider or higher than the overlap, and of a large word that a tile cuts Windows may read a few letters or
/// none. So the whole picture is read as well, made smaller: its word counts where the tiles show nothing, or only a part of
/// it.
/// </summary>
internal static class OcrTiles
{
    // Windows reads a picture of this size well; few words on one much larger come back as nothing or as rubbish.
    private const int MaxWidth = 2560;
    private const int MaxHeight = 1440;
    private const int OverlapX = 480;
    private const int OverlapY = 200;

    /// <summary>A word with its place in the whole picture.</summary>
    internal readonly record struct Word(string Text, AutoRect Rect);

    /// <summary>A region of the picture, and how much it is enlarged to be read.</summary>
    internal readonly record struct Part(AutoRect Region, double Scale);

    /// <summary>Reads parts of the picture and answers with the words of each.</summary>
    internal delegate IReadOnlyList<Word>[] Reader(IReadOnlyList<Part> parts);

    /// <summary>The regions a picture is read in at <paramref name="scale"/>; one when it is small enough.</summary>
    public static AutoRect[] Split(int width, int height, double scale)
    {
        var columns = Split(width, MaxWidth / scale, OverlapX / scale);
        var rows = Split(height, MaxHeight / scale, OverlapY / scale);
        return [.. rows.SelectMany(row => columns.Select(column => new AutoRect(column.Start, row.Start, column.End, row.End)))];
    }

    /// <summary>The lines of a picture that <see cref="Split(int, int, double)"/> cuts into <paramref name="tiles"/>.</summary>
    public static List<List<Word>> Read(int width, int height, double scale, AutoRect[] tiles, Reader reader)
    {
        var smaller = Math.Min(scale, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
        var read = reader([.. tiles.Select(t => new Part(t, scale)), new Part(new AutoRect(0, 0, width, height), smaller)]);
        var whole = new List<(Word Word, double Clearance)>();
        var cut = new List<Word>();
        for (var i = 0; i < tiles.Length; i++)
        {
            foreach (var word in read[i])
            {
                if (IsCut(word.Rect, tiles[i], width, height))
                    cut.Add(word);
                else
                    whole.Add((word, Clearance(word.Rect, tiles[i], width, height)));
            }
        }

        // In this order, because the farther a word is from its tile's edge, the surer it is whole, and because small letters
        // are read better in a tile. A later reading of a place counts when it shows more than all it overlaps: an edge can
        // leave the end of one word so close to the next that Windows reads the two as one.
        var kept = new List<Word>();
        foreach (var word in whole.OrderByDescending(w => w.Clearance).Select(w => w.Word).Concat(read[^1]))
        {
            var others = kept.FindAll(k => Overlap(k.Rect, word.Rect));
            if (others.Exists(o => IsSamePlace(o.Rect, word.Rect)))
            {
                if (!ShowsMoreThan(word, others))
                    continue;
                kept.RemoveAll(others.Contains);
            }
            kept.Add(word);
        }

        // At its tile's edge a word often ends in a misread letter, so it only fills a place where nothing else was read. A
        // single letter there is mostly a part of one.
        foreach (var word in cut.Where(w => Letters(w).Length > 1).OrderByDescending(w => w.Rect.Width))
        {
            if (!kept.Exists(k => IsSamePlace(k.Rect, word.Rect)))
                kept.Add(word);
        }
        return Order(ToLines(kept));
    }

    private static (int Start, int End)[] Split(int length, double max, double overlap)
    {
        if (length <= max)
            return [(0, length)];
        var count = (int)Math.Ceiling((length - overlap) / (max - overlap));
        var size = (length + (count - 1) * overlap) / count;
        return
        [
            .. Enumerable
                .Range(0, count)
                .Select(i => i * (size - overlap))
                .Select(start => ((int)start, Math.Min(length, (int)Math.Ceiling(start + size)))),
        ];
    }

    // Closer to the cut than a space is wide, a word may be the rest of a longer one.
    private static bool IsCut(AutoRect word, AutoRect tile, int width, int height) =>
        Clearance(word, tile, width, height) < 0.6 * word.Height;

    // The distance to the nearest edge where the tile, and not the picture, ends.
    private static double Clearance(AutoRect word, AutoRect tile, int width, int height)
    {
        var clearance = double.PositiveInfinity;
        if (tile.Left > 0)
            clearance = Math.Min(clearance, word.Left - tile.Left);
        if (tile.Top > 0)
            clearance = Math.Min(clearance, word.Top - tile.Top);
        if (tile.Right < width)
            clearance = Math.Min(clearance, tile.Right - word.Right);
        if (tile.Bottom < height)
            clearance = Math.Min(clearance, tile.Bottom - word.Bottom);
        return clearance;
    }

    // Whether a reading holds all that the others do, marks as well, and further letters. A longer reading with other letters
    // is as likely to be wrong, and a mark beside the same letters is mostly something in the background. The smaller picture
    // shows many an icon or mark as a letter or a digit, and then it lacks the mark that a tile read.
    private static bool ShowsMoreThan(Word word, List<Word> others)
    {
        // Where the tiles read nothing of an icon beside a number, its room tells: a digit seldom takes more than 1.4 times the
        // average of its number, and an icon often does. Letters differ too much for that.
        var further = word.Text.Length - others.Sum(o => o.Text.Length);
        var fits = (word.Rect.Width - Around(others).Width) * word.Text.Length <= 1.4 * word.Rect.Width * further;
        return further > 0
            && Letters(word).Length > others.Sum(o => Letters(o).Length)
            && others.TrueForAll(o => word.Text.Contains(o.Text, StringComparison.OrdinalIgnoreCase))
            && (fits || others.Exists(o => o.Text.Any(char.IsLetter)));
    }

    private static string Letters(Word word) => string.Concat(word.Text.Where(char.IsLetterOrDigit));

    // Whether two rectangles are readings of one place.
    private static bool IsSamePlace(AutoRect a, AutoRect b) => Overlap(a, b) && (Covers(a, b) || Covers(b, a));

    // A title and a small label between its letters do not overlap, though their rectangles do.
    private static bool Overlap(AutoRect a, AutoRect b) => a.IntersectsWith(b) && !IsLabel(a, b) && !IsLabel(b, a);

    private static bool IsLabel(AutoRect small, AutoRect large) =>
        3 * small.Height <= large.Height && 3 * small.Width <= large.Width;

    // Whether most of a rectangle lies in another.
    private static bool Covers(AutoRect outer, AutoRect inner)
    {
        long width = Math.Min(outer.Right, inner.Right) - Math.Max(outer.Left, inner.Left);
        long height = Math.Min(outer.Bottom, inner.Bottom) - Math.Max(outer.Top, inner.Top);
        return width > 0 && height > 0 && 2 * width * height > (long)inner.Width * inner.Height;
    }

    private static bool IsSameRow(AutoRect a, AutoRect b) =>
        2 * (Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top)) > Math.Min(a.Height, b.Height);

    private static List<List<Word>> ToLines(List<Word> words)
    {
        var lines = new List<List<Word>>();
        foreach (var word in words.OrderBy(w => w.Rect.Left))
        {
            var line = lines.Where(l => IsNext(l[^1].Rect, word.Rect)).MinBy(l => word.Rect.Left - l[^1].Rect.Right);
            if (line is null)
                lines.Add([word]);
            else
                line.Add(word);
        }
        return lines;
    }

    // Windows itself starts a new line where the gap is about one and a half times the font's size. A label inside a title's
    // rectangle ends before the title's word does, and is no part of its line.
    private static bool IsNext(AutoRect word, AutoRect next)
    {
        var height = Math.Max(word.Height, next.Height);
        return IsSameRow(word, next) && next.Left - word.Right < 2 * height && next.Left > word.Left && next.Right > word.Right;
    }

    // Line under line as long as a paragraph goes on, so that a text can be found across its line breaks.
    private static List<List<Word>> Order(List<List<Word>> lines)
    {
        var waiting = lines
            .Select(words => (Words: words, Rect: Around(words)))
            .OrderBy(l => l.Rect.Top)
            .ThenBy(l => l.Rect.Left)
            .ToList();
        var ordered = new List<List<Word>>();
        while (waiting.Count > 0)
        {
            var next = 0;
            while (next >= 0)
            {
                var (words, rect) = waiting[next];
                waiting.RemoveAt(next);
                ordered.Add(words);
                next = waiting.FindIndex(l =>
                    l.Rect.Left < rect.Right
                    && l.Rect.Right > rect.Left
                    && l.Rect.Top - rect.Bottom > -rect.Height / 2
                    && l.Rect.Top - rect.Bottom < 1.5 * rect.Height
                );
            }
        }
        return ordered;
    }

    private static AutoRect Around(List<Word> words) =>
        new(words.Min(w => w.Rect.Left), words.Min(w => w.Rect.Top), words.Max(w => w.Rect.Right), words.Max(w => w.Rect.Bottom));
}
