using Darkraise.Imaging.Primitives;

namespace Darkraise.Ocr.Layout;

/// <summary>A line of text on a page.</summary>
/// <param name="Bounds">Where it is, with room for all letters that go up or down.</param>
/// <param name="Letters">About how many letters it has.</param>
/// <param name="IsCell">Whether it stands in a table beside the line before it.</param>
internal readonly record struct PageLine(RectI Bounds, int Letters, bool IsCell = false);

/// <summary>
/// Finds the lines of a page and the order in which they are read. The page is cut along white space: where several lines
/// stand side by side, the gap between them is a gutter, unless they are the cells of a table, which are read row by row.
/// </summary>
internal sealed class PageLayout
{
    private const int MaxDepth = 24;

    // In heights of a letter: gaps that are gutters beside a few lines, and beside many.
    private const double WideGutter = 2.5;
    private const double Gutter = 1.4;
    private const double FewLines = 4;
    private const double ManyLines = 14;

    // How long a column may be empty beside another.
    private const double MostRowsBeside = 60;

    private readonly double _letter;

    private readonly List<List<PageLine>> _blocks = [];

    private readonly bool _isFromRight;
    private readonly CancellationToken _cancellationToken;

    private PageLayout(double letter, bool isFromRight, CancellationToken cancellationToken) =>
        (_letter, _isFromRight, _cancellationToken) = (letter, isFromRight, cancellationToken);

    /// <summary>The height that most letters have; 0 when there are none.</summary>
    internal static double FindLetterHeight(IReadOnlyList<RectI> pieces)
    {
        // By the ink they take: a page has more specks than letters sometimes.
        var heights = new SortedDictionary<int, long>();
        long all = 0;
        foreach (RectI piece in pieces)
        {
            if (piece.Height < 5 || piece.Width < 2 || piece.Width > 6 * piece.Height || piece.Height > 6 * piece.Width)
                continue;
            long weight = Math.Min(piece.Width, 100);
            heights[piece.Height] = heights.GetValueOrDefault(piece.Height) + weight;
            all += weight;
        }

        long seen = 0;
        foreach ((int height, long weight) in heights)
        {
            seen += weight;
            if (seen * 2 >= all)
                return height;
        }

        return 0;
    }

    /// <summary>Whether a piece may be a letter or some letters that touch, and no speck, rule or picture.</summary>
    internal static bool IsLetter(RectI piece, double letter) =>
        piece.Height >= 0.5 * letter
        && piece.Height <= 5 * letter
        && piece.Width <= 25 * letter
        && piece.Width >= 0.08 * letter
        && piece.Width <= 25 * piece.Height;

    /// <summary>Finds the lines of a page, block by block in the order they are read.</summary>
    /// <param name="pieces">The pieces of ink.</param>
    /// <param name="letter">The height of a letter.</param>
    /// <param name="page">The whole page.</param>
    /// <param name="hasColumns">Whether lines may stand beside each other.</param>
    /// <param name="isFromRight">Whether the column on the right is read first.</param>
    /// <param name="cancellationToken">Ends the search.</param>
    internal static List<List<PageLine>> Find(
        IReadOnlyList<RectI> pieces,
        double letter,
        RectI page,
        bool hasColumns,
        bool isFromRight,
        CancellationToken cancellationToken
    )
    {
        if (letter == 0)
            return [];
        // Dots, accents and commas, from top to bottom.
        List<RectI> marks =
        [
            .. pieces
                .Where(piece =>
                    !IsLetter(piece, letter)
                    && piece.Width <= 1.5 * letter
                    && piece.Height <= 1.5 * letter
                    && Math.Max(piece.Width, piece.Height) >= 0.12 * letter
                )
                .OrderBy(piece => piece.Y),
        ];
        var layout = new PageLayout(letter, isFromRight, cancellationToken);
        layout.Cut([.. pieces.Where(piece => IsLetter(piece, letter))], marks, hasColumns ? 0 : MaxDepth);
        return layout.Finish(page, marks);
    }

    /// <summary>What stands beside each other: seen from the side, there is no gap in it.</summary>
    private sealed record Row(int Start, int End, List<RectI> Letters)
    {
        /// <summary>Where there is nothing, from left to right; the first and the last have no end.</summary>
        internal List<(int Start, int End)> Free { get; } = [];
    }

    private void Cut(List<RectI> letters, List<RectI> marks, int depth)
    {
        if (letters.Count == 0)
            return;
        List<Row> rows = depth >= MaxDepth ? [new Row(0, 0, letters)] : FindRows(letters, marks);
        int start = 0;
        for (int first = 0; depth < MaxDepth && first < rows.Count; first++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (FindGutter(rows, first, start) is not { } found)
                continue;
            AddBlock([.. rows[start..found.First].SelectMany(row => row.Letters)]);
            CutColumns(rows[found.First..(found.Last + 1)], marks, found.Gutters, depth);
            (start, first) = (found.Last + 1, found.Last);
        }

        AddBlock([.. rows[start..].SelectMany(row => row.Letters)]);
    }

    // Goes down from a row as long as the gaps of all rows have something in common.
    private (int First, int Last, List<(int Start, int End)> Gutters)? FindGutter(List<Row> rows, int first, int start)
    {
        List<(int Start, int End)> common = rows[first].Free[1..^1],
            gutters = [];
        int last = -1,
            seen = rows[first].End;
        for (int i = first; i < rows.Count && common.Count > 0; i++)
        {
            if (i > first)
                common = Intersect(common, rows[i].Free);
            // A row beside which there is nothing tells nothing by itself.
            if (common.Count == 0 || !common.Exists(gap => IsBetween(rows[i], gap)))
            {
                if (rows[i].Start - seen > MostRowsBeside * _letter)
                    break;
                continue;
            }

            seen = rows[i].End;
            double height = (rows[i].End - rows[first].Start) / _letter;
            double needed =
                height >= ManyLines ? Gutter
                : height >= FewLines ? WideGutter - (WideGutter - Gutter) * (height - FewLines) / (ManyLines - FewLines)
                : WideGutter * 2;
            List<(int Start, int End)> wide = [.. common.Where(gap => gap.End - gap.Start >= needed * _letter)];
            if (wide.Count > 0)
                (last, gutters) = (i, wide);
        }

        if (last < 0)
            return null;
        // The columns may begin and end at different heights.
        while (first > start && TryAdd(rows[first - 1], rows[first].Start - rows[first - 1].End))
            first--;
        while (last + 1 < rows.Count && TryAdd(rows[last + 1], rows[last + 1].Start - rows[last].End))
            last++;
        return (first, last, gutters);

        bool TryAdd(Row row, int distance)
        {
            if (distance > 1.8 * _letter)
                return false;
            // They are not quite upright always.
            List<(int Start, int End)> narrower = Intersect(gutters, row.Free);
            if (narrower.Count != gutters.Count)
                return false;
            gutters = narrower;
            return true;
        }
    }

    private static bool IsBetween(Row row, (int Start, int End) gap) =>
        row.Free[0].End <= gap.Start && row.Free[^1].Start >= gap.End;

    private List<(int Start, int End)> Intersect(List<(int Start, int End)> one, List<(int Start, int End)> other)
    {
        List<(int Start, int End)> both = [];
        for (int i = 0, j = 0; i < one.Count && j < other.Count; )
        {
            (int start, int end) = (Math.Max(one[i].Start, other[j].Start), Math.Min(one[i].End, other[j].End));
            if (end - start >= Gutter * _letter)
                both.Add((start, end));
            if (one[i].End < other[j].End)
                i++;
            else
                j++;
        }

        return both;
    }

    private void CutColumns(List<Row> rows, List<RectI> marks, List<(int Start, int End)> gutters, int depth)
    {
        int[] ends = [.. gutters.Select(gutter => gutter.End)];
        int ColumnOf(RectI letter)
        {
            int at = Array.BinarySearch(ends, letter.X),
                before = at < 0 ? ~at : at + 1;
            return _isFromRight ? ends.Length - before : before;
        }

        // A table has rows that go through all columns, and little in the cells of one, such as the numbers of a list.
        var cells = new int[gutters.Count + 1];
        var letters = new int[gutters.Count + 1];
        foreach (Row row in rows)
        {
            foreach (IGrouping<int, RectI> cell in row.Letters.GroupBy(ColumnOf))
            {
                cells[cell.Key]++;
                letters[cell.Key] += cell.Count();
            }
        }

        bool isTable =
            rows.Count > 1
            && rows.All(row => row.End - row.Start < 4 * _letter)
            && (letters.Sum() < 14.0 * cells.Sum() || letters.Zip(cells).Any(one => one.First < 8.0 * one.Second));
        if (isTable)
        {
            var table = new List<PageLine>();
            foreach (Row row in rows)
            {
                bool isCell = false;
                foreach (IGrouping<int, RectI> cell in row.Letters.GroupBy(ColumnOf).OrderBy(cell => cell.Key))
                {
                    foreach (PageLine line in FindLines([.. cell]))
                    {
                        table.Add(line with { IsCell = isCell });
                        isCell = true;
                    }
                }
            }

            _blocks.Add(table);
            return;
        }

        ILookup<int, RectI> own = marks
            .Skip(LowerBound(marks, rows[0].Start))
            .TakeWhile(mark => mark.Y < rows[^1].End)
            .ToLookup(ColumnOf);
        foreach (IGrouping<int, RectI> column in rows.SelectMany(row => row.Letters).GroupBy(ColumnOf).OrderBy(one => one.Key))
            Cut([.. column], [.. own[column.Key]], depth + 1);
    }

    private List<Row> FindRows(List<RectI> letters, List<RectI> marks)
    {
        var rows = new List<Row>();
        foreach (RectI letter in letters.OrderBy(letter => letter.Y))
        {
            if (rows.Count > 0 && letter.Y <= rows[^1].End)
            {
                rows[^1].Letters.Add(letter);
                rows[^1] = rows[^1] with { End = Math.Max(rows[^1].End, letter.Bottom) };
            }
            else
            {
                rows.Add(new Row(letter.Y, letter.Bottom, [letter]));
            }
        }

        // A comma is no letter, but fills the space after one.
        int mark = LowerBound(marks, rows.Count == 0 ? 0 : rows[0].Start);
        foreach (Row row in rows)
        {
            var all = new List<RectI>(row.Letters);
            int left = row.Letters.Min(letter => letter.X),
                right = row.Letters.Max(letter => letter.Right);
            for (; mark < marks.Count && marks[mark].Y < row.End; mark++)
            {
                if (marks[mark].Y >= row.Start && marks[mark].X >= left && marks[mark].X < right)
                    all.Add(marks[mark]);
            }

            // The letters of a title are larger, and so are the spaces between them.
            double least = Gutter * Math.Max(Median(row.Letters.Select(letter => (double)letter.Height)), _letter);
            int end = int.MinValue;
            foreach (RectI piece in all.OrderBy(piece => piece.X))
            {
                if (end == int.MinValue || piece.X - end >= least)
                    row.Free.Add((end, piece.X));
                end = Math.Max(end, piece.Right);
            }

            row.Free.Add((end, int.MaxValue));
        }

        return rows;
    }

    // The first mark that is not above a height.
    private static int LowerBound(List<RectI> marks, int y)
    {
        int low = 0,
            high = marks.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (marks[middle].Y < y)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    private void AddBlock(List<RectI> letters)
    {
        if (letters.Count == 0)
            return;
        List<PageLine> lines = FindLines(letters);
        // White space that is much higher than that between lines parts blocks.
        var block = new List<PageLine>();
        double gap = Median(lines.Zip(lines.Skip(1), (one, next) => (double)next.Bounds.Y - one.Bounds.Bottom));
        foreach (PageLine line in lines)
        {
            if (block.Count > 0 && line.Bounds.Y - block[^1].Bounds.Bottom > Math.Max(gap, 0) + 0.8 * _letter)
            {
                _blocks.Add(block);
                block = [];
            }

            block.Add(line);
        }

        if (block.Count > 0)
            _blocks.Add(block);
    }

    private List<PageLine> FindLines(List<RectI> letters)
    {
        // Small ones, such as quotes and hyphens, are not where the middle of a line is.
        var lines = new LetterLines(_letter);
        foreach (RectI letter in letters.Where(letter => !IsSmall(letter)).OrderBy(letter => letter.X))
            lines.Add(letter);
        lines.Join();
        List<RectI> left = [];
        foreach (RectI letter in letters.Where(IsSmall))
        {
            if (lines.FindNearest(letter, 0.6 * _letter) is { } line)
                line.Letters.Add(letter);
            else
                left.Add(letter);
        }

        // Text that is smaller than that of the page.
        foreach (RectI letter in left.OrderBy(letter => letter.X))
            lines.Add(letter);
        if (left.Count > 0)
            lines.Join();
        lines.JoinAccents();
        return [.. lines.All.Select(line => new PageLine(Around(line.Letters), line.Letters.Count))];

        bool IsSmall(RectI letter) => letter.Height < 0.7 * _letter;
    }

    private static RectI Around(IEnumerable<RectI> letters)
    {
        int left = int.MaxValue,
            top = int.MaxValue,
            right = int.MinValue,
            bottom = int.MinValue;
        foreach (RectI letter in letters)
        {
            (left, top) = (Math.Min(left, letter.X), Math.Min(top, letter.Y));
            (right, bottom) = (Math.Max(right, letter.Right), Math.Max(bottom, letter.Bottom));
        }

        return new RectI(left, top, right - left, bottom - top);
    }

    // Gives each mark to the line it is nearest to, and each line room above and below.
    private List<List<PageLine>> Finish(RectI page, List<RectI> marks)
    {
        // The lines near each part of the page.
        var near = new Dictionary<(int, int), List<(int Block, int Line)>>();
        double size = 8 * _letter;
        for (int block = 0; block < _blocks.Count; block++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            for (int line = 0; line < _blocks[block].Count; line++)
            {
                RectI bounds = _blocks[block][line].Bounds;
                for (int y = TileOf(bounds.Y - 2 * _letter); y <= TileOf(bounds.Bottom + 2 * _letter); y++)
                {
                    for (int x = TileOf(bounds.X - 3 * _letter); x <= TileOf(bounds.Right + 3 * _letter); x++)
                    {
                        if (!near.TryGetValue((x, y), out List<(int Block, int Line)>? tile))
                            near.Add((x, y), tile = []);
                        tile.Add((block, line));
                    }
                }
            }
        }

        var added = new Dictionary<(int, int), List<RectI>>();
        foreach (RectI mark in marks)
        {
            (int, int)? nearest = null;
            double least = 0.8 * _letter;
            var at = (TileOf(mark.X + mark.Width / 2.0), TileOf(mark.Y + mark.Height / 2.0));
            foreach ((int Block, int Line) one in near.GetValueOrDefault(at) ?? [])
            {
                RectI bounds = _blocks[one.Block][one.Line].Bounds;
                double beside = Math.Max(Math.Max(bounds.X - mark.Right, mark.X - bounds.Right), 0),
                    above = Math.Max(Math.Max(bounds.Y - mark.Bottom, mark.Y - bounds.Bottom), 0);
                if (beside > 2 * _letter || Math.Max(beside / 2.5, above) >= least)
                    continue;
                (nearest, least) = (one, Math.Max(beside / 2.5, above));
            }

            if (nearest is not { } place)
                continue;
            if (!added.TryGetValue(place, out List<RectI>? own))
                added.Add(place, own = []);
            own.Add(mark);
        }

        return
        [
            .. _blocks.Select(
                (block, i) =>
                    block
                        .Select(
                            (line, at) =>
                                line with
                                {
                                    Bounds = Widen(
                                        added.TryGetValue((i, at), out List<RectI>? own)
                                            ? Around([line.Bounds, .. own])
                                            : line.Bounds,
                                        page
                                    ),
                                }
                        )
                        .ToList()
            ),
        ];

        int TileOf(double place) => (int)Math.Floor(place / size);
    }

    private RectI Widen(RectI bounds, RectI page)
    {
        // A line without high or low letters needs their room too, as it tells the letters apart.
        int room = Math.Max((int)Math.Ceiling((1.6 * _letter - bounds.Height) / 2), 0),
            top = Math.Max(bounds.Y - room, page.Y),
            bottom = Math.Min(bounds.Bottom + room, page.Bottom);
        return new RectI(bounds.X, top, bounds.Width, bottom - top);
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? 0 : sorted[sorted.Length / 2];
    }
}
