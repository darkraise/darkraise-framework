using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Video.Vp9;

/// <summary>Smooths the edges of blocks and transforms.</summary>
/// <remarks>After vp9_loopfilter.c and vpx_dsp/loopfilter.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9EdgeFilter
{
    private readonly uint[] _wide = new uint[8];
    private readonly uint[] _usual = new uint[8];
    private readonly uint[] _narrow = new uint[8];
    private readonly uint[] _within = new uint[8];
    private readonly byte[] _levels = new byte[64];

    /// <summary>Smooths the edges of a frame, in its first planes.</summary>
    internal static void Smooth(Vp9Frame frame, int planes, int threads) =>
        // A square needs that above it and the one to the right of that.
        RowsInTurn.Run(
            (frame.Grid.Rows + 7) / 8,
            (frame.Grid.Columns + 7) / 8,
            1,
            threads,
            () => new Vp9EdgeFilter(),
            (filter, row, column) =>
            {
                for (int plane = 0; plane < planes; plane++)
                    filter.Smooth(frame, plane, 8 * row, 8 * column);
            }
        );

    /// <summary>Smooths the edges in a square of 64 x 64 pixels of one plane, those between columns first.</summary>
    internal void Smooth(Vp9Frame frame, int plane, int firstRow, int firstColumn)
    {
        Vp9Grid grid = frame.Grid;
        Vp9Format format = frame.Header.Format;
        int acrossShift = plane > 0 && format.IsHalfWide ? 1 : 0,
            downShift = plane > 0 && format.IsHalfHigh ? 1 : 0,
            stride = frame.Picture.Sizes[plane].Width,
            depth = format.Depth,
            sharpness = frame.Header.Sharpness,
            start = (firstRow * 8 >> downShift) * stride + (firstColumn * 8 >> acrossShift);
        int rows = Math.Min(8, grid.Rows - firstRow),
            columns = Math.Min(8, grid.Columns - firstColumn);
        Span<ushort> samples = frame.Picture.Planes[plane];
        for (int row = 0; row < rows; row += 1 << downShift)
        {
            Look(
                frame,
                plane,
                firstRow + row,
                firstColumn,
                row,
                columns,
                acrossShift,
                downShift,
                out uint wide,
                out uint usual,
                out uint narrow
            );
            if (firstColumn == 0)
                (wide, usual, narrow) = (wide & ~1u, usual & ~1u, narrow & ~1u);
            uint within = _within[row];
            int at = start + (row * 8 >> downShift) * stride;
            for (int i = 0; (wide | usual | narrow | within) >> i != 0; i++, at += 8)
            {
                int level = _levels[8 * row + i];
                int length = LengthOf(wide, usual, narrow, i);
                if (length > 0)
                    FilterAcross(samples, at, stride, length, level, sharpness, depth);
                if ((within >> i & 1) != 0)
                    FilterAcross(samples, at + 4, stride, 4, level, sharpness, depth);
            }
        }

        for (int row = 0; row < rows; row += 1 << downShift)
        {
            bool isFirst = firstRow + row == 0;
            uint wide = isFirst ? 0 : _wide[row],
                usual = isFirst ? 0 : _usual[row],
                narrow = isFirst ? 0 : _narrow[row],
                within = downShift != 0 && firstRow + row == grid.Rows - 1 ? 0 : _within[row];
            int at = start + (row * 8 >> downShift) * stride;
            for (int i = 0; (wide | usual | narrow | within) >> i != 0; i++, at += 8)
            {
                int level = _levels[8 * row + i];
                int length = LengthOf(wide, usual, narrow, i);
                if (length > 0)
                    FilterDown(samples, at, stride, length, level, sharpness, depth);
                if ((within >> i & 1) != 0)
                    FilterDown(samples, at + 4 * stride, stride, 4, level, sharpness, depth);
            }
        }
    }

    private static int LengthOf(uint wide, uint usual, uint narrow, int at) =>
        (wide >> at & 1) != 0 ? 16
        : (usual >> at & 1) != 0 ? 8
        : (narrow >> at & 1) != 0 ? 4
        : 0;

    // Finds which edges of a row of blocks are smoothed, and how widely.
    private void Look(
        Vp9Frame frame,
        int plane,
        int gridRow,
        int firstColumn,
        int row,
        int columns,
        int acrossShift,
        int downShift,
        out uint wide,
        out uint usual,
        out uint narrow
    )
    {
        Vp9Grid grid = frame.Grid;
        (wide, usual, narrow) = (0, 0, 0);
        (_wide[row], _usual[row], _narrow[row], _within[row]) = (0, 0, 0, 0);
        bool isLastRow = downShift != 0 && gridRow == grid.Rows - 1;
        for (int column = 0; column < columns; column += 1 << acrossShift)
        {
            ref readonly Vp9Block block = ref grid.Blocks[grid.Places[gridRow * grid.Columns + firstColumn + column]];
            int own = column >> acrossShift,
                ownRow = row >> downShift;
            uint bit = 1u << own;
            _levels[8 * row + own] = block.Level;
            if (block.Level == 0)
                continue;
            int size = block.Size;
            bool isEmpty = block.IsEmpty && !block.IsWithin,
                hasLeft = !isEmpty || (column & Math.Max(1 << Vp9Sizes.Widths[size] >> 1, 1) - 1) == 0,
                hasAbove = !isEmpty || (row & Math.Max(1 << Vp9Sizes.Heights[size] >> 1, 1) - 1) == 0,
                isLastColumn = acrossShift != 0 && firstColumn + column == grid.Columns - 1;
            int transform = plane == 0 ? block.Transform : Vp9Sizes.ColourTransform(block, frame.Header.Format);
            if (transform >= 2)
            {
                int every = (1 << transform - 1) - 1;
                if (hasLeft && (own & every) == 0)
                {
                    if (isLastColumn)
                        usual |= bit;
                    else
                        wide |= bit;
                }

                if (hasAbove && (ownRow & every) == 0)
                    (isLastRow ? _usual : _wide)[row] |= bit;
                continue;
            }

            if (hasLeft)
            {
                if (transform == 1 || (own & 3) == 0)
                    usual |= bit;
                else
                    narrow |= bit;
            }

            if (hasAbove)
                (transform == 1 || (ownRow & 3) == 0 ? _usual : _narrow)[row] |= bit;
            if (!isEmpty && transform == 0 && !isLastColumn)
                _within[row] |= bit;
        }
    }

    private static void FilterDown(Span<ushort> samples, int at, int stride, int length, int level, int sharpness, int depth)
    {
        int half = length == 16 ? 8 : 4;
        ref ushort first = ref samples[at - half * stride];
        _ = samples[at + (half - 1) * stride + 7];
        Span<Vector128<ushort>> lines = stackalloc Vector128<ushort>[16];
        lines = lines[..(2 * half)];
        for (int i = 0; i < lines.Length; i++)
            lines[i] = Vector128.LoadUnsafe(ref Unsafe.Add(ref first, i * stride));
        int changed = Filter(lines, length, level, sharpness, depth);
        for (int i = half - changed; i < half + changed; i++)
            lines[i].StoreUnsafe(ref Unsafe.Add(ref first, i * stride));
    }

    private static void FilterAcross(Span<ushort> samples, int at, int stride, int length, int level, int sharpness, int depth)
    {
        int half = length == 16 ? 8 : 4;
        ref ushort first = ref samples[at - half];
        _ = samples[at + 7 * stride + half - 1];
        Span<Vector128<ushort>> lines = stackalloc Vector128<ushort>[16];
        lines = lines[..(2 * half)];
        for (int part = 0; part < lines.Length; part += 8)
        {
            for (int i = 0; i < 8; i++)
                lines[part + i] = Vector128.LoadUnsafe(ref Unsafe.Add(ref first, i * stride + part));
            SampleVectors.Transpose(lines.Slice(part, 8));
        }

        if (Filter(lines, length, level, sharpness, depth) == 0)
            return;
        for (int part = 0; part < lines.Length; part += 8)
        {
            SampleVectors.Transpose(lines.Slice(part, 8));
            for (int i = 0; i < 8; i++)
                lines[part + i].StoreUnsafe(ref Unsafe.Add(ref first, i * stride + part));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Apart(Vector128<ushort> a, Vector128<ushort> b) => Vector128.Max(a, b) - Vector128.Min(a, b);

    /// <summary>Smooths eight places of an edge, whose samples lie in as many vectors before it as behind it.</summary>
    /// <returns>How many samples on each side may have changed.</returns>
    internal static int Filter(Span<Vector128<ushort>> lines, int length, int level, int sharpness, int depth)
    {
        int inner = level >> (sharpness > 0 ? 1 : 0) + (sharpness > 4 ? 1 : 0);
        if (sharpness > 0)
            inner = Math.Min(inner, 9 - sharpness);
        inner = Math.Max(inner, 1);
        int outer = 2 * (level + 2) + inner,
            shift = depth - 8,
            half = lines.Length / 2;
        ref Vector128<ushort> middle = ref lines[half];
        Vector128<ushort> p3 = lines[half - 4],
            p2 = lines[half - 3],
            p1 = lines[half - 2],
            p0 = lines[half - 1],
            q0 = middle,
            q1 = lines[half + 1],
            q2 = lines[half + 2],
            q3 = lines[half + 3];
        Vector128<ushort> apart0 = Vector128.Max(Apart(p1, p0), Apart(q1, q0));
        Vector128<ushort> most = Vector128.Max(
            apart0,
            Vector128.Max(Vector128.Max(Apart(p3, p2), Apart(p2, p1)), Vector128.Max(Apart(q2, q1), Apart(q3, q2)))
        );
        Vector128<ushort> edge = (Apart(p0, q0) << 1) + (Apart(p1, q1) >>> 1);
        Vector128<ushort> mask =
            Vector128.LessThanOrEqual(most, Vector128.Create((ushort)(inner << shift)))
            & Vector128.LessThanOrEqual(edge, Vector128.Create((ushort)(outer << shift)));
        if (mask == Vector128<ushort>.Zero)
            return 0;

        Vector128<ushort> flat = Vector128<ushort>.Zero,
            flatWide = flat,
            step = Vector128.Create((ushort)(1 << shift));
        if (length >= 8)
        {
            Vector128<ushort> far = Vector128.Max(
                Vector128.Max(Apart(p2, p0), Apart(q2, q0)),
                Vector128.Max(Apart(p3, p0), Apart(q3, q0))
            );
            flat = mask & Vector128.LessThanOrEqual(Vector128.Max(apart0, far), step);
            if (length == 16 && flat != Vector128<ushort>.Zero)
            {
                far = Vector128<ushort>.Zero;
                for (int i = 0; i < 4; i++)
                    far = Vector128.Max(far, Vector128.Max(Apart(lines[i], p0), Apart(lines[15 - i], q0)));
                flatWide = flat & Vector128.LessThanOrEqual(far, step);
            }
        }

        Span<Vector128<ushort>> wide = stackalloc Vector128<ushort>[16],
            usual = stackalloc Vector128<ushort>[8];
        bool isWide = flatWide != Vector128<ushort>.Zero,
            isFlat = flat != Vector128<ushort>.Zero;
        if (isWide)
            Mean(lines, wide, 4);
        if (isFlat)
            Mean(lines.Slice(half - 4, 8), usual, 3);
        if (flat != mask)
            SmoothNarrow(
                lines.Slice(half - 2, 4),
                mask,
                Vector128.GreaterThan(apart0, Vector128.Create((ushort)(level >> 4 << shift))),
                depth
            );
        if (!isFlat)
            return 2;
        for (int i = 1; i < 7; i++)
            lines[half - 4 + i] = Vector128.ConditionalSelect(flat, usual[i], lines[half - 4 + i]);
        if (!isWide)
            return 3;
        for (int i = 1; i < 15; i++)
            lines[i] = Vector128.ConditionalSelect(flatWide, wide[i], lines[i]);
        return 7;
    }

    // Changes two samples on each side, or only one where they differ much.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SmoothNarrow(Span<Vector128<ushort>> lines, Vector128<ushort> mask, Vector128<ushort> isSteep, int depth)
    {
        Vector128<short> p1 = lines[0].AsInt16(),
            p0 = lines[1].AsInt16(),
            q0 = lines[2].AsInt16(),
            q1 = lines[3].AsInt16(),
            steep = isSteep.AsInt16(),
            least = Vector128.Create((short)-(1 << depth - 1)),
            most = Vector128.Create((short)((1 << depth - 1) - 1)),
            limit = Vector128.Create((short)((1 << depth) - 1));
        Vector128<short> change = Limit(p1 - q1) & steep,
            apart = q0 - p0;
        change = Limit(change + apart + apart + apart) & mask.AsInt16();
        Vector128<short> behind = Vector128.Min(change + Vector128.Create((short)4), most) >> 3,
            before = Vector128.Min(change + Vector128.Create((short)3), most) >> 3;
        lines[2] = Within(q0 - behind);
        lines[1] = Within(p0 + before);
        change = Vector128.AndNot((behind + Vector128<short>.One) >> 1, steep);
        lines[3] = Within(q1 - change);
        lines[0] = Within(p1 + change);

        Vector128<short> Limit(Vector128<short> value) => Vector128.Min(Vector128.Max(value, least), most);

        Vector128<ushort> Within(Vector128<short> value) =>
            Vector128.Min(Vector128.Max(value, Vector128<short>.Zero), limit).AsUInt16();
    }

    // Each sample becomes the mean of those around it, itself counted twice, and the last one instead of what lies beyond.
    private static void Mean(ReadOnlySpan<Vector128<ushort>> lines, Span<Vector128<ushort>> smooth, int bits)
    {
        int last = lines.Length - 1,
            reach = lines.Length / 2 - 1;
        Vector128<ushort> sum = Vector128.Create((ushort)(1 << bits - 1));
        for (int i = 1 - reach; i <= 1 + reach; i++)
            sum += lines[Math.Max(i, 0)];
        for (int i = 1; i < last; i++)
        {
            smooth[i] = (sum + lines[i]) >>> bits;
            sum += lines[Math.Min(i + 1 + reach, last)] - lines[Math.Max(i - reach, 0)];
        }
    }
}
