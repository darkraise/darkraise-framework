using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Painting;

/// <summary>Pieces that found their places on a sheet at one scale.</summary>
/// <param name="Scale">The texels of a unit of length at detail 1.</param>
/// <param name="Pieces">The pieces.</param>
[Experimental("DRMODEL001")]
internal sealed record PackedSheet(double Scale, IReadOnlyList<PlacedPiece> Pieces)
{
    /// <summary>
    /// Lays the pieces out at a scale: draws each, takes what would lie over itself off it as a piece of its own, and
    /// looks for places, the tallest first.
    /// </summary>
    /// <param name="surface">The surface the pieces are of.</param>
    /// <param name="pieces">The pieces.</param>
    /// <param name="scale">The texels of a unit of length at detail 1.</param>
    /// <param name="size">The side of the sheet in texels.</param>
    /// <param name="cell">The texels of a packed cell; <see cref="SheetPacking.Gap"/> cells stay free between two pieces.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The sheet, or null when not all find a place.</returns>
    public static PackedSheet? Try(
        FlatPieces surface,
        IReadOnlyList<FlatPiece> pieces,
        double scale,
        int size,
        int cell,
        CancellationToken cancellationToken
    )
    {
        long room = (long)size * size;
        var drawn = new List<PlacedPiece>(pieces.Count);
        var waiting = new Stack<FlatPiece>(pieces.Reverse());
        while (waiting.TryPop(out FlatPiece? piece))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (piece.Size.Y * piece.Detail * scale > size)
                return null;
            (PlacedPiece placed, List<int> over) = PlacedPiece.Draw(piece, scale, cell);
            room -= placed.Texels;
            if (room < 0)
                return null;
            drawn.Add(placed);
            if (over.Count == 0)
                continue;
            foreach (FlatPiece other in surface.Again(over))
                waiting.Push(other);
        }

        var packing = new SheetPacking(size / cell);
        foreach (PlacedPiece placed in drawn.OrderByDescending(p => p.Height).ThenByDescending(p => p.Width))
        {
            if (packing.Put(placed.Cells(), placed.Width, cancellationToken) is not (int x, int y))
                return null;
            (placed.X, placed.Y) = (x * cell, y * cell);
        }

        return new PackedSheet(scale, drawn);
    }
}

/// <summary>A piece drawn at a scale, no texel of it covered twice.</summary>
[Experimental("DRMODEL001")]
internal sealed class PlacedPiece
{
    /// <summary>The steps of a texel a corner may lie on: whole numbers, so that edges two triangles share are exactly the same.</summary>
    private const int Steps = 256;

    private readonly (int X, int Y)[] _corners;

    /// <summary>The stretches of <see cref="Cells"/> that are 1: where each begins, and its length.</summary>
    private readonly (int From, int Length)[] _runs;

    private PlacedPiece(int[] triangles, (int X, int Y)[] corners, byte[] cells, int width, int height, int texels)
    {
        Triangles = triangles;
        _corners = corners;
        _runs = RunsOf(cells);
        Width = width;
        Height = height;
        Texels = texels;
    }

    public int[] Triangles { get; }

    /// <summary>
    /// 1 for every cell the piece touches, row by row; made anew at each call, since a thin ring touches few cells of a
    /// large box, and many of them wait for their places at one time.
    /// </summary>
    public byte[] Cells()
    {
        var cells = new byte[Width * Height];
        foreach ((int from, int length) in _runs)
            cells.AsSpan(from, length).Fill(1);
        return cells;
    }

    /// <summary>The cells of a row.</summary>
    public int Width { get; }

    /// <summary>The rows of cells.</summary>
    public int Height { get; }

    /// <summary>The texels it covers.</summary>
    public int Texels { get; }

    /// <summary>The first column of its place on the sheet.</summary>
    public int X { get; set; }

    /// <summary>The first row of its place on the sheet.</summary>
    public int Y { get; set; }

    /// <summary>Draws a piece from the origin on.</summary>
    /// <returns>The piece, and the triangles that would lie over others of it, which it is without.</returns>
    public static (PlacedPiece Placed, List<int> Over) Draw(FlatPiece piece, double scale, int cell)
    {
        double by = scale * piece.Detail * Steps;
        var corners = new (int X, int Y)[piece.Corners.Length];
        (int right, int bottom) = (0, 0);
        for (int i = 0; i < corners.Length; i++)
        {
            corners[i] = ((int)Math.Round(piece.Corners[i].X * by), (int)Math.Round(piece.Corners[i].Y * by));
            (right, bottom) = (Math.Max(right, corners[i].X), Math.Max(bottom, corners[i].Y));
        }

        int cellSteps = Steps * cell;
        int width = Math.Max(1, (right + cellSteps - 1) / cellSteps);
        int height = Math.Max(1, (bottom + cellSteps - 1) / cellSteps);
        int stride = width * cell;
        var isTaken = new bool[stride * height * cell];
        var cells = new byte[width * height];
        var over = new List<int>();
        var kept = new List<int>(piece.Triangles.Length);
        int texels = 0;
        for (int t = 0; t < piece.Triangles.Length; t++)
        {
            var place = new TexelTriangle(corners[3 * t], corners[(3 * t) + 1], corners[(3 * t) + 2]);
            bool isFree = true;
            foreach ((int row, int from, int to) in place)
                isFree &= isTaken.AsSpan((row * stride) + from, to - from).IndexOf(true) < 0;
            if (!isFree)
            {
                over.Add(piece.Triangles[t]);
                continue;
            }

            kept.Add(t);
            foreach ((int row, int from, int to) in place)
            {
                isTaken.AsSpan((row * stride) + from, to - from).Fill(true);
                texels += to - from;
                int line = row / cell * width;
                for (int column = from / cell; column <= (to - 1) / cell; column++)
                    cells[line + column] = 1;
            }

            for (int c = 3 * t; c < (3 * t) + 3; c++)
                cells[(Math.Min(corners[c].Y / cellSteps, height - 1) * width) + Math.Min(corners[c].X / cellSteps, width - 1)] =
                    1;
        }

        int[] triangles = piece.Triangles;
        if (over.Count > 0)
        {
            triangles = [.. kept.Select(t => piece.Triangles[t])];
            corners = [.. kept.SelectMany(t => corners.AsSpan(3 * t, 3).ToArray())];
        }

        return (new PlacedPiece(triangles, corners, cells, width, height, texels), over);
    }

    private static (int From, int Length)[] RunsOf(ReadOnlySpan<byte> cells)
    {
        var runs = new List<(int, int)>();
        for (int at = 0; at < cells.Length; )
        {
            int from = cells[at..].IndexOf((byte)1);
            if (from < 0)
                break;
            from += at;
            int length = cells[from..].IndexOf((byte)0);
            length = length < 0 ? cells.Length - from : length;
            runs.Add((from, length));
            at = from + length;
        }

        return [.. runs];
    }

    /// <summary>The texture coordinate of a corner, counted through all triangles.</summary>
    public Vector2 CoordinateOf(int corner, int size) =>
        new(
            (float)(((X * (double)Steps) + _corners[corner].X) / (size * (double)Steps)),
            (float)(((Y * (double)Steps) + _corners[corner].Y) / (size * (double)Steps))
        );

    /// <summary>Writes its triangles' numbers into the texels they cover.</summary>
    public void Own(int[] owners, int size)
    {
        for (int t = 0; t < Triangles.Length; t++)
        {
            var place = new TexelTriangle(_corners[3 * t], _corners[(3 * t) + 1], _corners[(3 * t) + 2]);
            foreach ((int row, int from, int to) in place)
                owners.AsSpan(((Y + row) * size) + X + from, to - from).Fill(Triangles[t]);
        }
    }

    /// <summary>
    /// The texels whose middle lies in a triangle, row by row. A middle on an edge belongs to one side of it alone, so two
    /// triangles beside each other share none.
    /// </summary>
    private readonly struct TexelTriangle
    {
        private readonly (int X, int Y) _a;
        private readonly (int X, int Y) _b;
        private readonly (int X, int Y) _c;

        public TexelTriangle((int X, int Y) a, (int X, int Y) b, (int X, int Y) c)
        {
            long twice = ((long)(b.X - a.X) * (c.Y - a.Y)) - ((long)(b.Y - a.Y) * (c.X - a.X));
            (_a, _b, _c) = twice >= 0 ? (a, b, c) : (a, c, b);
        }

        public Enumerator GetEnumerator() => new(this);

        public struct Enumerator
        {
            private readonly TexelTriangle _of;
            private readonly int _last;
            private int _row;

            public Enumerator(TexelTriangle of)
            {
                _of = of;
                int top = Math.Min(of._a.Y, Math.Min(of._b.Y, of._c.Y));
                int bottom = Math.Max(of._a.Y, Math.Max(of._b.Y, of._c.Y));
                // The middles of the rows from top to bottom.
                _row = FloorDivide(top + (Steps / 2) - 1, Steps) - 1;
                _last = FloorDivide(bottom - (Steps / 2), Steps);
            }

            public (int Row, int From, int To) Current { get; private set; }

            public bool MoveNext()
            {
                while (++_row <= _last)
                {
                    long from = long.MinValue;
                    long to = long.MaxValue;
                    int y = (_row * Steps) + (Steps / 2);
                    if (
                        Cut(_of._a, _of._b, y, ref from, ref to)
                        && Cut(_of._b, _of._c, y, ref from, ref to)
                        && Cut(_of._c, _of._a, y, ref from, ref to)
                        && from < to
                    )
                    {
                        Current = (_row, (int)from, (int)to);
                        return true;
                    }
                }

                return false;
            }

            /// <summary>Narrows a row to the texels on the inner side of an edge; false when the edge lies level and the row beyond it.</summary>
            private static bool Cut((int X, int Y) a, (int X, int Y) b, int y, ref long from, ref long to)
            {
                long dx = b.X - a.X;
                long dy = b.Y - a.Y;
                // Inside is where dx * (y - a.Y) - dy * (x - a.X) is above 0, or 0 on a left or top edge.
                long side = dx * (y - a.Y);
                bool holdsEdge = dy < 0 || (dy == 0 && dx > 0);
                if (dy == 0)
                    return holdsEdge ? side >= 0 : side > 0;
                // x is the middle of a texel: column * Steps + Steps / 2.
                long fixedPart = side + (dy * a.X) - (dy * (Steps / 2));
                long step = dy * Steps;
                if (dy < 0)
                    // column >= -fixedPart / -step, the edge included.
                    from = Math.Max(from, CeilDivide(-fixedPart, -step));
                else
                    // column < fixedPart / step, the edge left out.
                    to = Math.Min(to, CeilDivide(fixedPart, step));
                return true;
            }
        }

        private static int FloorDivide(int a, int b) => (a / b) - (a % b != 0 && a < 0 ? 1 : 0);

        private static long CeilDivide(long a, long b) => (a / b) + (a % b != 0 && a > 0 ? 1 : 0);
    }
}
