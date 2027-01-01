// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/smooth/ftgrays.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Numerics;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Graphics.Rasterization;

// Exact-area coverage. A cell is a pixel an edge crosses; it sums the height the edges cover in it and twice the area to
// their left, as ftgrays does. Two things differ, neither of them in the result: the cells of a band of rows are a table
// instead of a linked list, and an edge enters a row by formula instead of by walking there, so what the clip hides costs
// nothing. ftgrays rounds each crossing from the edge's own end points, so the formula gives the same crossing.
internal static class CoverageRasterizer
{
    private const int OnePixel = EdgeList.OnePixel;
    private const int PixelBits = EdgeList.PixelBits;

    // Cells in one band: about two megabytes of cover and area.
    private const int BandCells = 1 << 17;
    private const int MaxBandRows = 64;

    /// <summary>Draws a path's coverage inside a clip.</summary>
    internal static void Draw(
        GraphicsPath path,
        in Matrix3x2D matrix,
        FillRule rule,
        RectI clip,
        GraphicsLimits limits,
        ICoverageSink sink,
        CancellationToken ct
    )
    {
        if (clip.Width <= 0 || clip.Height <= 0 || path.IsEmpty)
            return;
        using var edges = new EdgeList(limits.MaxPathPoints);
        edges.Add(path, matrix, clip, ct);
        if (edges.Edges.Length > 0)
            Draw(edges.Edges, rule, Shrink(edges, clip), limits, sink, ct);
    }

    // The part of the clip the edges can cover.
    private static RectI Shrink(EdgeList edges, RectI clip)
    {
        int left = int.MaxValue,
            top = int.MaxValue,
            right = int.MinValue,
            bottom = int.MinValue;
        foreach (EdgeList.Edge edge in edges.Edges)
        {
            left = Math.Min(left, Math.Min(edge.X1, edge.X2));
            right = Math.Max(right, Math.Max(edge.X1, edge.X2));
            top = Math.Min(top, Math.Min(edge.Y1, edge.Y2));
            bottom = Math.Max(bottom, Math.Max(edge.Y1, edge.Y2));
        }

        left = Math.Max(left >> PixelBits, clip.X);
        top = Math.Max(top >> PixelBits, clip.Y);
        // Once an edge to the right of the clip is dropped, what is left of the shape may reach the clip's end.
        right = edges.LeavesRight ? clip.X + clip.Width : Math.Min((right >> PixelBits) + 1, clip.X + clip.Width);
        bottom = Math.Min((bottom + OnePixel - 1) >> PixelBits, clip.Y + clip.Height);
        return new RectI(left, top, right - left, bottom - top);
    }

    private static void Draw(
        ReadOnlySpan<EdgeList.Edge> edges,
        FillRule rule,
        RectI region,
        GraphicsLimits limits,
        ICoverageSink sink,
        CancellationToken ct
    )
    {
        if (region.Width <= 0 || region.Height <= 0)
            return;
        int bandRows = Math.Clamp(BandCells / (region.Width + 1), 1, Math.Min(MaxBandRows, region.Height));
        int bands = (region.Height + bandRows - 1) / bandRows;
        // The edges in the order of their bands, where each band's start in it, and those of the band that is drawn.
        const int Few = 512;
        int numbers = checked((edges.Length * 2) + bands + 1);
        int[]? rented = numbers > Few ? ArrayPool<int>.Shared.Rent(numbers) : null;
        Span<int> all = rented ?? stackalloc int[Few],
            order = all[..edges.Length],
            active = all.Slice(edges.Length, edges.Length),
            starts = all.Slice(edges.Length * 2, bands + 1);
        var cells = new CellTable(region.X, region.Width, bandRows, limits.MaxEdgePixels);
        try
        {
            SortByBand(edges, region.Y, bandRows, order, starts);
            int alive = 0;
            for (int band = 0; band < bands; band++)
            {
                ct.ThrowIfCancellationRequested();
                int top = region.Y + (band * bandRows);
                int bottom = Math.Min(top + bandRows, region.Y + region.Height);
                foreach (int index in order[starts[band]..starts[band + 1]])
                    active[alive++] = index;
                if (alive == 0)
                    continue;

                cells.Start(top);
                int kept = 0;
                for (int i = 0; i < alive; i++)
                {
                    EdgeList.Edge edge = edges[active[i]];
                    cells.Add(edge, top, bottom);
                    if (LastRow(edge) >= bottom)
                        active[kept++] = active[i];
                }

                alive = kept;
                cells.Sweep(rule, bottom - top, sink);
            }
        }
        finally
        {
            cells.Dispose();
            if (rented is not null)
                ArrayPool<int>.Shared.Return(rented);
        }
    }

    private static int LastRow(EdgeList.Edge edge) => (Math.Max(edge.Y1, edge.Y2) - 1) >> PixelBits;

    // A counting sort of the edges by the band their first row is in; starts[b]..starts[b + 1] are band b's.
    private static void SortByBand(ReadOnlySpan<EdgeList.Edge> edges, int top, int bandRows, Span<int> order, Span<int> starts)
    {
        int bands = starts.Length - 1;
        starts.Clear();
        foreach (EdgeList.Edge edge in edges)
        {
            int band = Band(edge);
            if (band + 1 < bands)
                starts[band + 2]++;
        }

        for (int band = 2; band <= bands; band++)
            starts[band] += starts[band - 1];
        for (int i = 0; i < edges.Length; i++)
        {
            int band = Band(edges[i]);
            if (band < bands)
                order[starts[band + 1]++] = i;
        }

        int Band(EdgeList.Edge edge) =>
            Math.Min((Math.Max(Math.Min(edge.Y1, edge.Y2) >> PixelBits, top) - top) / bandRows, bands);
    }

    private struct CellTable : IDisposable
    {
        private readonly int _left;
        private readonly int _width;
        private readonly int _stride;
        private readonly int _words;
        private readonly long _maxSteps;

        // Two numbers a cell, cover and area; column 0 collects what lies left of the region. As 32-bit numbers they would
        // wrap where 16,384 edges cross a cell, and 32,768 shapes on each other would be none.
        private readonly long[] _sums;
        private readonly ulong[] _touched;
        private readonly byte[] _coverage;
        private int _top;
        private long _steps;

        internal CellTable(int left, int width, int rows, long maxSteps)
        {
            _left = left;
            _width = width;
            _stride = (width + 1) * 2;
            _words = (width >> 6) + 1;
            _maxSteps = maxSteps;
            _sums = ArrayPool<long>.Shared.Rent(checked(_stride * rows));
            _touched = ArrayPool<ulong>.Shared.Rent(_words * rows);
            _coverage = ArrayPool<byte>.Shared.Rent(width);
            _sums.AsSpan(0, _stride * rows).Clear();
            _touched.AsSpan(0, _words * rows).Clear();
        }

        public readonly void Dispose()
        {
            ArrayPool<long>.Shared.Return(_sums);
            ArrayPool<ulong>.Shared.Return(_touched);
            ArrayPool<byte>.Shared.Return(_coverage);
        }

        internal void Start(int top) => _top = top;

        // Adds the edge's part in the rows [top, bottom).
        internal void Add(EdgeList.Edge edge, int top, int bottom)
        {
            long dx = (long)edge.X2 - edge.X1,
                dy = (long)edge.Y2 - edge.Y1;
            int first = Math.Max(Math.Min(edge.Y1, edge.Y2) >> PixelBits, top),
                last = Math.Min(LastRow(edge), bottom - 1);
            int startRow = edge.Y1 >> PixelBits,
                endRow = edge.Y2 >> PixelBits;
            for (int row = first; row <= last; row++)
            {
                Count(1);
                int y1 = row == startRow ? edge.Y1 & (OnePixel - 1) : (dy > 0 ? 0 : OnePixel);
                int y2 = row == endRow ? edge.Y2 & (OnePixel - 1) : (dy > 0 ? OnePixel : 0);
                if (dx == 0)
                {
                    int column = Math.Max((edge.X1 >> PixelBits) - _left, -1) + 1;
                    Touch(row, column, y2 - y1, (edge.X1 & (OnePixel - 1)) * 2);
                    continue;
                }

                (int cell, int x) enter =
                    row == startRow
                        ? (edge.X1 >> PixelBits, edge.X1 & (OnePixel - 1))
                        : Crossing(edge, dx, dy, dy > 0 ? row : row + 1);
                (int cell, int x) leave =
                    row == endRow
                        ? (edge.X2 >> PixelBits, edge.X2 & (OnePixel - 1))
                        : Crossing(edge, dx, dy, dy > 0 ? row + 1 : row);
                AddRow(edge, dx, dy, row, enter, y1, leave, y2);
            }
        }

        // Where the edge crosses the top of a row: the cell and the position in it, as the up and down steps of
        // gray_render_line leave them. An edge that runs left and meets a corner has passed into the cell on the left.
        private static (int Cell, int X) Crossing(EdgeList.Edge edge, long dx, long dy, int row)
        {
            long height = Math.Abs(dy);
            long along = (dy > 0 ? 1 : -1) * dx * (((long)row << PixelBits) - edge.Y1);
            // The crossing's x coordinate is X1 + along / height.
            long whole = FloorDivide(along, height);
            long rest = along - (whole * height);
            long x = edge.X1 + whole;
            int cell = (int)(x >> PixelBits);
            long inCell = ((x & (OnePixel - 1)) * height) + rest;
            if (inCell == 0 && dx < 0 && dy < 0)
            {
                cell--;
                inCell = OnePixel * height;
            }

            return (cell, Scale(inCell, height));
        }

        private static long FloorDivide(long dividend, long divisor)
        {
            long quotient = dividend / divisor;
            return dividend % divisor < 0 ? quotient - 1 : quotient;
        }

        // FT_UDIV: a quotient below 256 by a 32-bit reciprocal, which can round an exact one down. The reciprocal of an edge
        // longer than FreeType takes, 2^16 pixels, is too coarse, so that one is divided.
        private static int Scale(long dividend, long divisor) =>
            divisor <= 1 << 24
                ? (int)(((ulong)dividend * (ulong)(0xFFFFFFFFL / divisor)) >> 32)
                : (int)Math.Min(dividend / divisor, OnePixel - 1);

        private void AddRow(
            EdgeList.Edge edge,
            long dx,
            long dy,
            int row,
            (int Cell, int X) enter,
            int y1,
            (int Cell, int X) leave,
            int y2
        )
        {
            (int cell, int x1) = enter;
            int end = leave.Cell;
            int right = _left + _width;
            if (Math.Min(cell, end) >= right)
                return;
            if (Math.Max(cell, end) < _left)
            {
                Touch(row, 0, y2 - y1, 0);
                return;
            }

            if (dx > 0)
            {
                // The height where the edge enters a cell from the left, times dx.
                if (cell < _left)
                {
                    int y = Scale(AtLeftOf(edge, dx, dy, row, _left), dx);
                    Touch(row, 0, y - y1, 0);
                    (cell, x1, y1) = (_left, 0, y);
                }

                int last = Math.Min(end, right);
                Count(last - cell);
                long product = cell < last ? AtLeftOf(edge, dx, dy, row, cell) : 0;
                for (; cell < last; cell++)
                {
                    product += dy * OnePixel;
                    int y = Scale(product, dx);
                    Touch(row, cell - _left + 1, y - y1, x1 + OnePixel);
                    (x1, y1) = (0, y);
                }
            }
            else
            {
                if (cell >= right)
                {
                    int y = Scale(-AtLeftOf(edge, dx, dy, row, right), -dx);
                    (cell, x1, y1) = (right - 1, OnePixel, y);
                }

                int last = Math.Max(end, _left - 1);
                Count(cell - last);
                long product = cell > last ? AtLeftOf(edge, dx, dy, row, cell) : 0;
                for (; cell > last; cell--)
                {
                    int y = Scale(-product, -dx);
                    product -= dy * OnePixel;
                    Touch(row, cell - _left + 1, y - y1, x1);
                    (x1, y1) = (OnePixel, y);
                }
            }

            if (cell < _left || (cell == end && cell < right))
                Touch(row, Math.Max(cell - _left, -1) + 1, y2 - y1, x1 + leave.X);
        }

        // prod of gray_render_line in a cell: dx times the height, in the row, at which the edge meets the cell's left side.
        private static long AtLeftOf(EdgeList.Edge edge, long dx, long dy, int row, int cell) =>
            (dx * (edge.Y1 - ((long)row << PixelBits))) - (dy * (edge.X1 - ((long)cell << PixelBits)));

        private void Count(int steps)
        {
            _steps += steps;
            if (_steps > _maxSteps)
                throw new LimitExceededException($"The path's edges cross more than {_maxSteps} pixels.");
        }

        private readonly void Touch(int row, int column, int height, int width)
        {
            int r = row - _top;
            int at = (r * _stride) + (column * 2);
            _sums[at] += height;
            _sums[at + 1] += height * width;
            _touched[(r * _words) + (column >> 6)] |= 1UL << (column & 63);
        }

        // Turns the band's cells into coverage and clears them.
        internal readonly void Sweep(FillRule rule, int rows, ICoverageSink sink)
        {
            long fill = rule == FillRule.EvenOdd ? 0x100 : long.MinValue;
            for (int r = 0; r < rows; r++)
            {
                Span<ulong> touched = _touched.AsSpan(r * _words, _words);
                Span<long> sums = _sums.AsSpan(r * _stride, _stride);
                long cover = 0;
                int next = 0,
                    first = -1;
                for (int word = 0; word < touched.Length; word++)
                {
                    ulong bits = touched[word];
                    if (bits == 0)
                        continue;
                    touched[word] = 0;
                    for (; bits != 0; bits &= bits - 1)
                    {
                        int column = (word << 6) + BitOperations.TrailingZeroCount(bits);
                        long height = sums[column * 2],
                            area = sums[(column * 2) + 1];
                        sums[column * 2] = 0;
                        sums[(column * 2) + 1] = 0;
                        int x = column - 1;
                        if (x < 0)
                        {
                            cover = height * (OnePixel * 2);
                            continue;
                        }

                        if (first < 0)
                        {
                            first = next = cover != 0 ? 0 : x;
                        }

                        if (x > next)
                            _coverage.AsSpan(next, x - next).Fill(Coverage(cover, fill));
                        cover += height * (OnePixel * 2);
                        _coverage[x] = Coverage(cover - area, fill);
                        next = x + 1;
                    }
                }

                if (cover != 0)
                {
                    first = Math.Max(first, 0);
                    _coverage.AsSpan(next, _width - next).Fill(Coverage(cover, fill));
                    next = _width;
                }

                if (first >= 0)
                    sink.Row(_left + first, _top + r, _coverage.AsSpan(first, next - first));
            }
        }

        private static byte Coverage(long area, long fill)
        {
            long coverage = area >> ((PixelBits * 2) + 1 - 8);
            if ((coverage & fill) != 0)
                coverage = ~coverage;
            return coverage > 255 && fill < 0 ? (byte)255 : (byte)coverage;
        }
    }
}
