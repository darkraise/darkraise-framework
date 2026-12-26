using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Comparing;

/// <summary>Finds the stretches in which a model's outline leaves a figure's.</summary>
[Experimental("DRMODEL001")]
internal static class OutlineFaults
{
    /// <summary>A difference counts from this many dots on, in both directions; less is the edge of a pixel.</summary>
    private const int Least = 3;

    /// <summary>The most stretches named for one view.</summary>
    private const int Most = 12;

    /// <param name="view">The view.</param>
    /// <param name="model">The pixels the model covers.</param>
    /// <param name="partAt">Per pixel the number of the part seen there, from 1, or 0.</param>
    /// <param name="names">The parts' names, the first for number 1.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static IReadOnlyList<OutlineFault> Find(
        ReferenceView view,
        PictureMask model,
        int[] partAt,
        string[] names,
        CancellationToken cancellationToken
    )
    {
        // Equal keys that touch are one stretch: the same part, on the same side of the figure's middle, too wide or not.
        var keys = new int[partAt.Length];
        foreach (bool tooWide in (bool[])[true, false])
        {
            byte[] cells = Differing(view, model, tooWide);
            Open(cells, view.Width, view.Height, cancellationToken);
            Mark(cells, view, tooWide, partAt, keys, cancellationToken);
        }

        List<Stretch> stretches = Collect(keys, view.Width, cancellationToken);
        return
        [
            .. stretches
                .Where(stretch => stretch.Area >= Least * Least)
                .OrderByDescending(stretch => stretch.Area)
                .ThenBy(stretch => stretch.FromRow)
                .ThenBy(stretch => stretch.Columns)
                .Take(Most)
                .Select(stretch => Describe(view, stretch, names)),
        ];
    }

    private static byte[] Differing(ReferenceView view, PictureMask model, bool tooWide)
    {
        byte[] figure = view.Figure.Cells;
        byte[]? leftOut = view.LeftOut?.Cells;
        var cells = new byte[figure.Length];
        for (int i = 0; i < cells.Length; i++)
            if (model.Cells[i] == (tooWide ? 1 : 0) && figure[i] == (tooWide ? 0 : 1) && (leftOut is null || leftOut[i] == 0))
                cells[i] = 1;
        return cells;
    }

    /// <summary>Keeps only the pixels that lie in a full square of <see cref="Least"/> by <see cref="Least"/>.</summary>
    private static void Open(byte[] cells, int width, int height, CancellationToken cancellationToken)
    {
        var kept = new byte[cells.Length];
        for (int y = 0; y + Least <= height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x + Least <= width; x++)
            {
                bool full = true;
                for (int i = 0; i < Least && full; i++)
                    full = cells.AsSpan(((y + i) * width) + x, Least).IndexOf((byte)0) < 0;
                for (int i = 0; i < Least && full; i++)
                    kept.AsSpan(((y + i) * width) + x, Least).Fill(1);
            }
        }

        kept.CopyTo(cells, 0);
    }

    /// <summary>Gives every differing run of a row the part that sticks out, or for a gap the part beside it.</summary>
    private static void Mark(
        byte[] cells,
        ReferenceView view,
        bool tooWide,
        int[] partAt,
        int[] keys,
        CancellationToken cancellationToken
    )
    {
        int width = view.Width;
        int above = 0;
        for (int start = 0; start < cells.Length; start += width)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                if (cells[start + x] == 0)
                    continue;
                int from = x;
                while (x < width && cells[start + x] != 0)
                    x++;
                // The gap's nearer end that touches the model; a gap that touches nothing keeps the part of the row above.
                int beside = tooWide ? 0 : Beside(partAt, start, from, x, width);
                above = beside != 0 ? beside : above;
                for (int at = from; at < x; at++)
                    keys[start + at] = new Key(tooWide ? partAt[start + at] : above, at + 0.5 >= view.Centre, tooWide).Number;
            }
        }
    }

    private static int Beside(int[] partAt, int row, int from, int to, int width)
    {
        // The edge of the model may lie a dot or two away, because thin differences were dropped.
        for (int away = 1; away <= Least; away++)
        {
            if (from - away >= 0 && partAt[row + from - away] != 0)
                return partAt[row + from - away];
            if (to - 1 + away < width && partAt[row + to - 1 + away] != 0)
                return partAt[row + to - 1 + away];
        }

        return 0;
    }

    private static List<Stretch> Collect(int[] keys, int width, CancellationToken cancellationToken)
    {
        var stretches = new List<Stretch>();
        var pending = new Stack<int>();
        for (int start = 0; start < keys.Length; start++)
        {
            int key = keys[start];
            if (key == 0)
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            var stretch = new Stretch(key);
            keys[start] = 0;
            pending.Push(start);
            while (pending.TryPop(out int at))
            {
                int x = at % width;
                stretch.Add(at / width, x);
                if (x > 0)
                    Visit(at - 1);
                if (x + 1 < width)
                    Visit(at + 1);
                if (at >= width)
                    Visit(at - width);
                if (at + width < keys.Length)
                    Visit(at + width);
            }

            stretches.Add(stretch);

            void Visit(int at)
            {
                if (keys[at] != key)
                    return;
                keys[at] = 0;
                pending.Push(at);
            }
        }

        return stretches;
    }

    private static OutlineFault Describe(ReferenceView view, Stretch stretch, string[] names)
    {
        (PictureDirection direction, bool turned) = PictureMeasures.DirectionOf(view.Turn);
        Key key = Key.Of(stretch.Key);
        double middle = ((double)stretch.Columns / stretch.Area) + 0.5 - view.Centre;
        middle = turned ? -middle : middle;
        (int mostRow, int mostDots) = stretch.Rows.OrderByDescending(row => row.Value).ThenBy(row => row.Key).First();
        return new OutlineFault
        {
            View = view.Name,
            TooWide = key.TooWide,
            FromRow = stretch.FromRow,
            ToRow = stretch.Rows.Keys.Max(),
            Side = direction switch
            {
                PictureDirection.OwnLeft => middle >= 0 ? OutlineSide.OwnLeft : OutlineSide.OwnRight,
                PictureDirection.Back => middle >= 0 ? OutlineSide.Back : OutlineSide.Front,
                _ => middle >= 0 ? OutlineSide.PictureRight : OutlineSide.PictureLeft,
            },
            Middle = middle,
            Dots = (double)stretch.Area / stretch.Rows.Count,
            MostDots = mostDots,
            MostRow = mostRow,
            Area = stretch.Area,
            Part = key.Part > 0 ? names[key.Part - 1] : null,
        };
    }

    /// <summary>What a stretch has in common, as a number that is never 0.</summary>
    private readonly record struct Key(int Part, bool ToTheRight, bool TooWide)
    {
        public int Number => (Part * 4) + (ToTheRight ? 2 : 0) + (TooWide ? 1 : 0) + 1;

        public static Key Of(int number) => new((number - 1) / 4, ((number - 1) & 2) != 0, ((number - 1) & 1) != 0);
    }

    private sealed class Stretch(int key)
    {
        public int Key { get; } = key;

        public int Area { get; private set; }

        public long Columns { get; private set; }

        public int FromRow { get; private set; } = int.MaxValue;

        public Dictionary<int, int> Rows { get; } = [];

        public void Add(int row, int column)
        {
            Area++;
            Columns += column;
            FromRow = Math.Min(FromRow, row);
            Rows[row] = Rows.GetValueOrDefault(row) + 1;
        }
    }
}
