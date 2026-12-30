using System.Runtime.Intrinsics;

namespace Darkraise.Video.Vp9;

/// <summary>Makes blocks from the samples above them and to their left.</summary>
/// <remarks>After vp9_reconintra.c and vpx_dsp/intrapred.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9Within
{
    // Kernels take 16 samples at once, also behind the last one.
    private const int First = 16;

    private readonly ushort[] _above = new ushort[First + 64 + 16];
    private readonly ushort[] _left = new ushort[32 + 16];
    private readonly ushort[] _border = new ushort[64 + 16];

    /// <summary>Tells which transform goes with a way to make a block.</summary>
    internal static int KindOf(int mode) =>
        mode switch
        {
            Vp9Mode.Down or Vp9Mode.D117 or Vp9Mode.D63 => 1,
            Vp9Mode.Across or Vp9Mode.D153 or Vp9Mode.D207 => 2,
            Vp9Mode.D135 or Vp9Mode.Slope => 3,
            _ => 0,
        };

    /// <summary>Makes a square.</summary>
    /// <param name="samples">The samples of the plane.</param>
    /// <param name="stride">How many lie between two rows.</param>
    /// <param name="x">Where the square is.</param>
    /// <param name="y">In which row it begins.</param>
    /// <param name="planeWidth">How many samples of a row are decoded.</param>
    /// <param name="planeHeight">How many rows are.</param>
    /// <param name="size">From 0 for 4 x 4 to 3 for 32 x 32.</param>
    /// <param name="mode">How it is made.</param>
    /// <param name="hasAbove">Whether there are samples above.</param>
    /// <param name="hasLeft">Whether there are some to the left.</param>
    /// <param name="hasRight">Whether those above and to the right belong to the same block.</param>
    /// <param name="depth">How many bits a sample has.</param>
    internal void Make(
        Span<ushort> samples,
        int stride,
        int x,
        int y,
        int planeWidth,
        int planeHeight,
        int size,
        int mode,
        bool hasAbove,
        bool hasLeft,
        bool hasRight,
        int depth
    )
    {
        int width = 4 << size,
            middle = 1 << depth - 1,
            at = y * stride + x;
        Span<ushort> to = samples[at..];
        ReadOnlySpan<ushort> above,
            left;
        if (mode != Vp9Mode.Across && mode != Vp9Mode.D207)
        {
            Span<ushort> own = _above.AsSpan(First, 64);
            if (hasAbove)
            {
                int count = Math.Min(hasRight && size == 0 ? 8 : width, planeWidth - x);
                samples.Slice(at - stride, count).CopyTo(own);
                own[count..(2 * width)].Fill(own[count - 1]);
                _above[First - 1] = hasLeft ? samples[at - stride - 1] : (ushort)(middle + 1);
            }
            else
            {
                _above.AsSpan(First - 1, 2 * width + 1).Fill((ushort)(middle - 1));
            }
        }

        if (mode is not (Vp9Mode.Down or Vp9Mode.D45 or Vp9Mode.D63))
        {
            Span<ushort> own = _left.AsSpan(0, width);
            if (hasLeft)
            {
                int count = Math.Min(width, planeHeight - y);
                for (int i = 0; i < count; i++)
                    own[i] = samples[at + i * stride - 1];
                own[count..].Fill(own[count - 1]);
            }
            else
            {
                own.Fill((ushort)(middle + 1));
            }
        }

        above = _above.AsSpan(First, 2 * width);
        left = _left.AsSpan(0, width);
        int corner = _above[First - 1];
        switch (mode)
        {
            case Vp9Mode.Mean:
                Fill(to, stride, width, (ushort)MeanOf(above[..width], left, hasAbove, hasLeft, middle));
                break;
            case Vp9Mode.Down:
                for (int row = 0; row < width; row++)
                    above[..width].CopyTo(to[(row * stride)..]);
                break;
            case Vp9Mode.Across:
                for (int row = 0; row < width; row++)
                    to.Slice(row * stride, width).Fill(left[row]);
                break;
            case Vp9Mode.Slope:
                MakeSlope(to, stride, width, above, left, corner, (1 << depth) - 1);
                break;
            case Vp9Mode.D45:
                MakeD45(to, stride, width, above);
                break;
            case Vp9Mode.D63:
                MakeD63(to, stride, width, above);
                break;
            case Vp9Mode.D135:
                MakeD135(to, stride, width, above, left, corner);
                break;
            case Vp9Mode.D117:
                MakeD117(to, stride, width, above, left, corner);
                break;
            case Vp9Mode.D153:
                MakeD153(to, stride, width, above, left, corner);
                break;
            default:
                MakeD207(to, stride, width, left);
                break;
        }
    }

    private static void Fill(Span<ushort> to, int stride, int width, ushort value)
    {
        for (int row = 0; row < width; row++)
            to.Slice(row * stride, width).Fill(value);
    }

    private static int MeanOf(ReadOnlySpan<ushort> above, ReadOnlySpan<ushort> left, bool hasAbove, bool hasLeft, int middle)
    {
        if (!hasAbove && !hasLeft)
            return middle;
        int sum = 0,
            count = 0;
        if (hasAbove)
        {
            foreach (ushort sample in above)
                sum += sample;
            count += above.Length;
        }

        if (hasLeft)
        {
            foreach (ushort sample in left)
                sum += sample;
            count += left.Length;
        }

        return (sum + (count >> 1)) / count;
    }

    private static ushort Two(int a, int b) => (ushort)(a + b + 1 >> 1);

    private static ushort Three(int a, int b, int c) => (ushort)(a + 2 * b + c + 2 >> 2);

    private static void MakeSlope(
        Span<ushort> to,
        int stride,
        int width,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        int corner,
        int most
    )
    {
        for (int row = 0; row < width; row++)
        {
            Span<ushort> line = to.Slice(row * stride, width);
            int change = left[row] - corner,
                column = 0;
            for (; column <= width - 8; column += 8)
            {
                Vector128<short> sum = Vector128.Create(above[column..]).AsInt16() + Vector128.Create((short)change);
                Vector128
                    .Min(Vector128.Max(sum, Vector128<short>.Zero), Vector128.Create((short)most))
                    .AsUInt16()
                    .CopyTo(line[column..]);
            }

            for (; column < width; column++)
                line[column] = (ushort)Math.Clamp(above[column] + change, 0, most);
        }
    }

    private void MakeD45(Span<ushort> to, int stride, int width, ReadOnlySpan<ushort> above)
    {
        Span<ushort> border = _border.AsSpan(0, 2 * width);
        if (width == 4)
        {
            for (int i = 0; i < 6; i++)
                border[i] = Three(above[i], above[i + 1], above[i + 2]);
            border[6] = above[7];
        }
        else
        {
            for (int i = 0; i < width - 1; i++)
                border[i] = Three(above[i], above[i + 1], above[i + 2]);
            border[(width - 1)..].Fill(above[width - 1]);
        }

        for (int row = 0; row < width; row++)
            border.Slice(row, width).CopyTo(to[(row * stride)..]);
    }

    private static void MakeD63(Span<ushort> to, int stride, int width, ReadOnlySpan<ushort> above)
    {
        if (width == 4)
        {
            // The last ones differ from what the rule would give.
            for (int row = 0; row < 4; row++)
            {
                Span<ushort> line = to.Slice(row * stride, 4);
                for (int column = 0; column < 4; column++)
                {
                    int i = (row >> 1) + column;
                    line[column] = (row & 1) == 0 ? Two(above[i], above[i + 1]) : Three(above[i], above[i + 1], above[i + 2]);
                }
            }

            return;
        }

        Span<ushort> first = to[..width],
            second = to.Slice(stride, width);
        for (int column = 0; column < width; column++)
        {
            first[column] = Two(above[column], above[column + 1]);
            second[column] = Three(above[column], above[column + 1], above[column + 2]);
        }

        for (int row = 2; row < width; row++)
        {
            Span<ushort> line = to.Slice(row * stride, width);
            int skipped = row >> 1;
            ((row & 1) == 0 ? first : second)[skipped..].CopyTo(line);
            line[(width - skipped)..].Fill(above[width - 1]);
        }
    }

    // The samples from below left to above right, each mixed with those beside it.
    private void MakeD135(
        Span<ushort> to,
        int stride,
        int width,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        int corner
    )
    {
        Span<ushort> border = _border.AsSpan(0, 2 * width);
        for (int i = 0; i < width - 2; i++)
            border[i] = Three(left[width - 3 - i], left[width - 2 - i], left[width - 1 - i]);
        border[width - 2] = Three(corner, left[0], left[1]);
        border[width - 1] = Three(left[0], corner, above[0]);
        border[width] = Three(corner, above[0], above[1]);
        for (int i = 0; i < width - 2; i++)
            border[width + 1 + i] = Three(above[i], above[i + 1], above[i + 2]);
        for (int row = 0; row < width; row++)
            border.Slice(width - 1 - row, width).CopyTo(to[(row * stride)..]);
    }

    private static void MakeD117(
        Span<ushort> to,
        int stride,
        int width,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        int corner
    )
    {
        Span<ushort> first = to[..width],
            second = to.Slice(stride, width);
        first[0] = Two(corner, above[0]);
        second[0] = Three(left[0], corner, above[0]);
        second[1] = Three(corner, above[0], above[1]);
        for (int column = 1; column < width; column++)
            first[column] = Two(above[column - 1], above[column]);
        for (int column = 2; column < width; column++)
            second[column] = Three(above[column - 2], above[column - 1], above[column]);
        to[2 * stride] = Three(corner, left[0], left[1]);
        for (int row = 3; row < width; row++)
            to[row * stride] = Three(left[row - 3], left[row - 2], left[row - 1]);
        for (int row = 2; row < width; row++)
            to.Slice((row - 2) * stride, width - 1).CopyTo(to[(row * stride + 1)..]);
    }

    private static void MakeD153(
        Span<ushort> to,
        int stride,
        int width,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        int corner
    )
    {
        to[0] = Two(corner, left[0]);
        to[1] = Three(left[0], corner, above[0]);
        to[2] = Three(corner, above[0], above[1]);
        for (int column = 3; column < width; column++)
            to[column] = Three(above[column - 3], above[column - 2], above[column - 1]);
        to[stride] = Two(left[0], left[1]);
        to[stride + 1] = Three(corner, left[0], left[1]);
        for (int row = 2; row < width; row++)
        {
            to[row * stride] = Two(left[row - 1], left[row]);
            to[row * stride + 1] = Three(left[row - 2], left[row - 1], left[row]);
        }

        for (int row = 1; row < width; row++)
            to.Slice((row - 1) * stride, width - 2).CopyTo(to[(row * stride + 2)..]);
    }

    private static void MakeD207(Span<ushort> to, int stride, int width, ReadOnlySpan<ushort> left)
    {
        ushort last = left[width - 1];
        to.Slice((width - 1) * stride, width).Fill(last);
        for (int row = width - 2; row >= 0; row--)
        {
            Span<ushort> line = to.Slice(row * stride, width);
            line[0] = Two(left[row], left[row + 1]);
            line[1] = Three(left[row], left[row + 1], left[Math.Min(row + 2, width - 1)]);
            to.Slice((row + 1) * stride, width - 2).CopyTo(line[2..]);
        }
    }
}
