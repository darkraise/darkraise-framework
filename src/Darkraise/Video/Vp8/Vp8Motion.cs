using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Video.Vp8;

/// <summary>Takes blocks from another picture, also from between its pixels and from outside of it (RFC 6386, 18).</summary>
/// <remarks>After reconinter.c and filter.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp8Motion
{
    private const int Most = 16,
        Before = 2,
        After = 3,
        Lanes = 8;

    private readonly byte[] _edge = new byte[(Most + Before + After) * EdgeStride];
    private readonly byte[] _rows = new byte[(Most + Before + After) * Most + Lanes];

    private const int EdgeStride = 48;

    internal bool IsBilinear { get; set; }

    /// <summary>Copies a block.</summary>
    /// <param name="plane">The samples of the other picture.</param>
    /// <param name="stride">How many a row has.</param>
    /// <param name="height">How many rows there are.</param>
    /// <param name="x">Where the block would be if it did not move.</param>
    /// <param name="y">The same, from the top.</param>
    /// <param name="vector">How it moves, in eighths of a sample.</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="at">The place in that of its first sample.</param>
    /// <param name="targetStride">How many samples a row of the target has.</param>
    /// <param name="columns">How wide the block is: 4, 8 or 16.</param>
    /// <param name="rows">How high it is: up to 16.</param>
    internal void Copy(
        byte[] plane,
        int stride,
        int height,
        int x,
        int y,
        Vector vector,
        byte[] target,
        int at,
        int targetStride,
        int columns,
        int rows
    )
    {
        x += vector.X >> 3;
        y += vector.Y >> 3;
        int from = y * stride + x;
        if (x < Before || y < Before || x + columns + After > stride || y + rows + After > height)
        {
            Extend(plane, stride, height, x, y, columns, rows);
            (plane, stride, from) = (_edge, EdgeStride, Before * EdgeStride + Before);
        }

        // From here on nothing is checked for each sample.
        ArgumentOutOfRangeException.ThrowIfNegative(from - Before * stride - Before);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(from + (rows + After - 1) * stride + columns + Lanes, plane.Length);
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(at + (rows - 1) * targetStride + columns, target.Length);
        ref byte source = ref plane[from],
            result = ref target[at];
        int right = vector.X & 7,
            down = vector.Y & 7;
        if (right == 0 && down == 0)
        {
            for (int i = 0; i < rows; i++)
            {
                Unsafe.CopyBlockUnaligned(
                    ref Unsafe.Add(ref result, i * targetStride),
                    ref Unsafe.Add(ref source, i * stride),
                    (uint)columns
                );
            }

            return;
        }

        if (IsBilinear)
        {
            ref byte between = ref _rows[0];
            Mix(ref source, stride, 1, right, ref between, Most, columns, rows + 1);
            Mix(ref between, Most, Most, down, ref result, targetStride, columns, rows);
        }
        else if (down == 0)
        {
            Filter(ref source, stride, 1, right, ref result, targetStride, columns, rows);
        }
        else if (right == 0)
        {
            Filter(ref source, stride, stride, down, ref result, targetStride, columns, rows);
        }
        else
        {
            ref byte between = ref _rows[0];
            Filter(
                ref Unsafe.Subtract(ref source, Before * stride),
                stride,
                1,
                right,
                ref between,
                Most,
                columns,
                rows + Before + After
            );
            Filter(ref Unsafe.Add(ref between, Before * Most), Most, Most, down, ref result, targetStride, columns, rows);
        }
    }

    // Beyond its edges a picture goes on with the samples there.
    private void Extend(byte[] plane, int stride, int height, int x, int y, int columns, int rows)
    {
        x -= Before;
        y -= Before;
        columns += Before + After;
        int before = Math.Clamp(-x, 0, columns),
            inside = Math.Clamp(stride - x, before, columns) - before;
        for (int i = 0; i < rows + Before + After; i++)
        {
            ReadOnlySpan<byte> from = plane.AsSpan(Math.Clamp(y + i, 0, height - 1) * stride, stride);
            Span<byte> to = _edge.AsSpan(i * EdgeStride, columns);
            to[..before].Fill(from[0]);
            if (inside > 0)
                from.Slice(x + before, inside).CopyTo(to[before..]);
            to[(before + inside)..].Fill(from[^1]);
        }
    }

    private static void Filter(
        ref byte source,
        int stride,
        int step,
        int place,
        ref byte target,
        int targetStride,
        int columns,
        int rows
    )
    {
        ReadOnlySpan<short> factors =
        [
            0,
            0,
            128,
            0,
            0,
            0,
            0,
            -6,
            123,
            12,
            -1,
            0,
            2,
            -11,
            108,
            36,
            -8,
            1,
            0,
            -9,
            93,
            50,
            -6,
            0,
            3,
            -16,
            77,
            77,
            -16,
            3,
            0,
            -6,
            50,
            93,
            -9,
            0,
            1,
            -8,
            36,
            108,
            -11,
            2,
            0,
            -1,
            12,
            123,
            -6,
            0,
        ];
        factors = factors.Slice(6 * place, 6);
        Vector128<short> first = Vector128.Create(factors[0]),
            second = Vector128.Create(factors[1]),
            third = Vector128.Create(factors[2]),
            fourth = Vector128.Create(factors[3]),
            fifth = Vector128.Create(factors[4]),
            sixth = Vector128.Create(factors[5]),
            half = Vector128.Create((short)64);
        for (int i = 0; i < rows; i++)
        {
            for (int j = 0; j < columns; j += Lanes)
            {
                ref byte at = ref Unsafe.Add(ref source, i * stride + j);
                // What is below 0 comes first, so that only the last sum can be too large, and that is white anyway.
                Vector128<short> sum =
                    Load(ref Unsafe.Subtract(ref at, step)) * second
                    + Load(ref Unsafe.Add(ref at, 2 * step)) * fifth
                    + Load(ref Unsafe.Subtract(ref at, 2 * step)) * first
                    + Load(ref Unsafe.Add(ref at, 3 * step)) * sixth
                    + half
                    + Load(ref at) * third;
                sum = Vector128.AddSaturate(sum, Load(ref Unsafe.Add(ref at, step)) * fourth) >> 7;
                Store(sum, ref Unsafe.Add(ref target, i * targetStride + j), columns);
            }
        }
    }

    private static void Mix(
        ref byte source,
        int stride,
        int step,
        int place,
        ref byte target,
        int targetStride,
        int columns,
        int rows
    )
    {
        Vector128<short> first = Vector128.Create((short)(128 - 16 * place)),
            second = Vector128.Create((short)(16 * place)),
            half = Vector128.Create((short)64);
        for (int i = 0; i < rows; i++)
        {
            for (int j = 0; j < columns; j += Lanes)
            {
                ref byte at = ref Unsafe.Add(ref source, i * stride + j);
                Vector128<short> sum = Load(ref at) * first + half;
                if (place != 0)
                    sum += Load(ref Unsafe.Add(ref at, step)) * second;
                Store(sum >>> 7, ref Unsafe.Add(ref target, i * targetStride + j), columns);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Load(ref byte at) =>
        Vector128.WidenLower(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref at)).AsByte()).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(Vector128<short> values, ref byte at, int columns)
    {
        values = Vector128.Min(Vector128.Max(values, Vector128<short>.Zero), Vector128.Create((short)255));
        Vector128<byte> bytes = Vector128.Narrow(values.AsUInt16(), values.AsUInt16());
        if (columns == 4)
            Unsafe.WriteUnaligned(ref at, bytes.AsUInt32().ToScalar());
        else
            Unsafe.WriteUnaligned(ref at, bytes.AsUInt64().ToScalar());
    }
}
