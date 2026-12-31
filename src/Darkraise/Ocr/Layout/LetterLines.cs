using Darkraise.Imaging.Primitives;

namespace Darkraise.Ocr.Layout;

/// <summary>The lines that are found letter by letter, by the height at which they are.</summary>
internal sealed class LetterLines(double letterHeight)
{
    // More than half of the highest letter, so that no line is overlooked.
    private const int Reach = 4;
    private const double LeastOverlap = 0.45;
    private const double SameOverlap = 0.5;

    // How high an accent is and how far from its letter, in heights of the letter, how many there are for each letter, and how
    // many of them have a letter. A smaller line of text beside a large one is further away, or has more letters.
    private const double MostAccent = 0.7;
    private const double MostGap = 0.3;
    private const double MostAccents = 0.7;
    private const double LeastOver = 0.8;

    private readonly Dictionary<int, List<LetterLine>> _shelves = [];

    /// <summary>The lines from top to bottom.</summary>
    internal IEnumerable<LetterLine> All => _shelves.Values.SelectMany(shelf => shelf).OrderBy(line => line.Middle);

    /// <summary>Adds a letter to the line that it is beside, or begins one with it. Letters come from left to right.</summary>
    internal void Add(RectI letter)
    {
        LetterLine? best = null;
        double most = LeastOverlap;
        foreach (LetterLine line in Near((letter.Y + letter.Bottom) / 2.0))
        {
            double overlap = line.Overlap(letter.Y, letter.Bottom);
            if (overlap > most)
                (best, most) = (line, overlap);
        }

        int? shelf = best is null ? null : ShelfOf(best.Middle);
        best ??= new LetterLine();
        best.Add(letter);
        if (ShelfOf(best.Middle) == shelf)
            return;
        if (shelf is { } old)
            _shelves[old].Remove(best);
        Put(best);
    }

    /// <summary>Finds the line whose middle part is nearest to a small letter.</summary>
    internal LetterLine? FindNearest(RectI letter, double most)
    {
        double middle = (letter.Y + letter.Bottom) / 2.0;
        LetterLine? best = null;
        foreach (LetterLine line in Near(middle))
        {
            double distance = Math.Max(Math.Max(line.Top - middle, middle - line.Bottom), 0);
            if (distance < most)
                (best, most) = (line, distance);
        }

        return best;
    }

    /// <summary>Puts together what came out as two, as when a line began with a high or a low letter.</summary>
    internal void Join()
    {
        LetterLine[] lines = [.. All];
        _shelves.Clear();
        LetterLine? last = null;
        foreach (LetterLine line in lines)
        {
            if (last is not null && line.Overlap(last.Top, last.Bottom) > SameOverlap)
            {
                var joined = new LetterLine();
                foreach (RectI letter in last.Letters.Concat(line.Letters).OrderBy(letter => letter.X))
                    joined.Add(letter);
                last = joined;
                continue;
            }

            if (last is not null)
                Put(last);
            last = line;
        }

        if (last is not null)
            Put(last);
    }

    /// <summary>Gives the accents of large letters, which are as high as the letters of the page, back to these.</summary>
    internal void JoinAccents()
    {
        LetterLine[] lines = [.. All];
        var gone = new bool[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            foreach (int beside in (int[])[i + 1, i - 1])
            {
                if (beside < 0 || beside >= lines.Length || gone[beside] || !IsAccents(lines[i], lines[beside]))
                    continue;
                gone[i] = true;
                lines[beside].Letters.AddRange(lines[i].Letters);
                _shelves[ShelfOf(lines[i].Middle)].Remove(lines[i]);
                break;
            }
        }
    }

    private static bool IsAccents(LetterLine accents, LetterLine line)
    {
        double height = line.Bottom - line.Top;
        if (accents.Bottom - accents.Top > MostAccent * height || accents.Letters.Count > MostAccents * line.Letters.Count)
            return false;
        RectI[] letters = [.. line.Letters.OrderBy(letter => letter.X)];
        int at = 0,
            over = 0;
        foreach (RectI accent in accents.Letters.OrderBy(letter => letter.X))
        {
            while (at < letters.Length && letters[at].Right <= accent.X)
                at++;
            if (
                at < letters.Length
                && letters[at].X < accent.Right
                && Math.Max(letters[at].Y - accent.Bottom, accent.Y - letters[at].Bottom) < MostGap * height
            )
                over++;
        }

        return over >= LeastOver * accents.Letters.Count;
    }

    private int ShelfOf(double middle) => (int)(middle / letterHeight);

    private void Put(LetterLine line)
    {
        int shelf = ShelfOf(line.Middle);
        if (!_shelves.TryGetValue(shelf, out List<LetterLine>? own))
            _shelves.Add(shelf, own = []);
        own.Add(line);
    }

    private IEnumerable<LetterLine> Near(double middle)
    {
        int shelf = ShelfOf(middle);
        for (int i = shelf - Reach; i <= shelf + Reach; i++)
        {
            if (!_shelves.TryGetValue(i, out List<LetterLine>? own))
                continue;
            foreach (LetterLine line in own)
                yield return line;
        }
    }
}
