using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Comparing;

/// <summary>Which pixels of a picture belong to something, such as its figure.</summary>
[Experimental("DRMODEL001")]
public sealed class PictureMask
{
    internal PictureMask(int width, int height)
        : this(width, height, new byte[checked(width * height)]) { }

    internal PictureMask(int width, int height, byte[] cells)
    {
        Width = width;
        Height = height;
        Cells = cells;
    }

    /// <summary>The picture's width.</summary>
    public int Width { get; }

    /// <summary>The picture's height.</summary>
    public int Height { get; }

    /// <summary>Whether the pixel belongs to it; no pixel outside the picture does.</summary>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    public bool this[int x, int y] => (uint)x < (uint)Width && (uint)y < (uint)Height && Cells[(y * Width) + x] != 0;

    /// <summary>1 for a pixel that belongs to it and 0 for another, row by row.</summary>
    internal byte[] Cells { get; }

    /// <summary>The pixels of one row: 1 for one that belongs to it, else 0.</summary>
    /// <param name="y">The row.</param>
    public ReadOnlySpan<byte> GetRow(int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Height);
        return Cells.AsSpan(y * Width, Width);
    }

    /// <summary>The number of pixels that belong to it.</summary>
    public long Count()
    {
        long count = 0;
        foreach (byte cell in Cells)
            count += cell;
        return count;
    }

    /// <summary>Its first and last row and column, or null when it is empty.</summary>
    internal (int Left, int Top, int Right, int Bottom)? Bounds()
    {
        int left = Width;
        int right = -1;
        int top = -1;
        int bottom = -1;
        for (int y = 0; y < Height; y++)
        {
            ReadOnlySpan<byte> row = GetRow(y);
            int first = row.IndexOf((byte)1);
            if (first < 0)
                continue;
            left = Math.Min(left, first);
            right = Math.Max(right, row.LastIndexOf((byte)1));
            if (top < 0)
                top = y;
            bottom = y;
        }

        return top < 0 ? null : (left, top, right, bottom);
    }

    /// <summary>Sets every pixel whose middle lies in one of the polygons (even-odd) to <paramref name="value"/>.</summary>
    internal void Paint(IReadOnlyList<ReadOnlyMemory<Vector2>> polygons, byte value, CancellationToken cancellationToken)
    {
        var crossings = new List<float>();
        foreach (ReadOnlyMemory<Vector2> polygon in polygons)
        {
            for (int y = 0; y < Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<Vector2> points = polygon.Span;
                float middle = y + 0.5f;
                crossings.Clear();
                for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
                {
                    Vector2 a = points[j];
                    Vector2 b = points[i];
                    if (a.Y <= middle != b.Y <= middle)
                        crossings.Add(a.X + ((middle - a.Y) / (b.Y - a.Y) * (b.X - a.X)));
                }

                crossings.Sort();
                for (int i = 0; i + 1 < crossings.Count; i += 2)
                {
                    int from = (int)Math.Clamp(MathF.Ceiling(crossings[i] - 0.5f), 0, Width);
                    int to = (int)Math.Clamp(MathF.Ceiling(crossings[i + 1] - 0.5f), 0, Width);
                    if (to > from)
                        Cells.AsSpan((y * Width) + from, to - from).Fill(value);
                }
            }
        }
    }

    /// <summary>
    /// One step outwards over the four neighbours (<paramref name="value"/> 1) or inwards (0), <paramref name="steps"/>
    /// times. What lies outside the picture changes nothing.
    /// </summary>
    internal static void Spread(byte[] cells, int width, int height, byte value, int steps, CancellationToken cancellationToken)
    {
        var before = new byte[cells.Length];
        for (int step = 0; step < steps; step++)
        {
            cells.CopyTo(before, 0);
            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int at = row + x;
                    if (
                        (x > 0 && before[at - 1] == value)
                        || (x + 1 < width && before[at + 1] == value)
                        || (y > 0 && before[at - width] == value)
                        || (y + 1 < height && before[at + width] == value)
                    )
                        cells[at] = value;
                }
            }
        }
    }

    /// <summary>
    /// Numbers the areas of pixels equal to <paramref name="value"/> that hang together over the four neighbours, from 1
    /// on in reading order; every other pixel gets 0.
    /// </summary>
    internal static (int[] Labels, int Count) Areas(
        byte[] cells,
        int width,
        int height,
        byte value,
        CancellationToken cancellationToken
    )
    {
        var labels = new int[cells.Length];
        var pending = new Stack<int>();
        int count = 0;
        for (int start = 0; start < cells.Length; start++)
        {
            if (cells[start] != value || labels[start] != 0)
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            labels[start] = ++count;
            pending.Push(start);
            while (pending.TryPop(out int at))
            {
                int x = at % width;
                if (x > 0)
                    Visit(at - 1);
                if (x + 1 < width)
                    Visit(at + 1);
                if (at >= width)
                    Visit(at - width);
                if (at + width < cells.Length)
                    Visit(at + width);
            }
        }

        return (labels, count);

        void Visit(int at)
        {
            if (cells[at] != value || labels[at] != 0)
                return;
            labels[at] = count;
            pending.Push(at);
        }
    }
}
