using System.Runtime.CompilerServices;

namespace Darkraise.Video.H264;

/// <summary>Makes samples of coefficients (ITU-T H.264, 8.5.10 to 8.5.15).</summary>
internal static class H264Transform
{
    /// <summary>Adds a block of 4 by 4, and clears its coefficients.</summary>
    internal static void AddSmall(Span<ushort> target, int stride, Span<int> block, int most)
    {
        block = block[..16];
        for (int i = 0; i < 16; i += 4)
        {
            int a = block[i] + block[i + 2],
                b = block[i] - block[i + 2],
                c = (block[i + 1] >> 1) - block[i + 3],
                d = block[i + 1] + (block[i + 3] >> 1);
            (block[i], block[i + 1], block[i + 2], block[i + 3]) = (a + d, b + c, b - c, a - d);
        }

        for (int x = 0; x < 4; x++)
        {
            int a = block[x] + block[x + 8] + 32,
                b = block[x] - block[x + 8] + 32,
                c = (block[x + 4] >> 1) - block[x + 12],
                d = block[x + 4] + (block[x + 12] >> 1);
            Add(ref target[x], a + d >> 6, most);
            Add(ref target[stride + x], b + c >> 6, most);
            Add(ref target[2 * stride + x], b - c >> 6, most);
            Add(ref target[3 * stride + x], a - d >> 6, most);
        }

        block.Clear();
    }

    /// <summary>Adds a block of 8 by 8, and clears its coefficients.</summary>
    internal static void AddLarge(Span<ushort> target, int stride, Span<int> block, int most)
    {
        block = block[..64];
        for (int row = 0; row < 64; row += 8)
            Turn(block[row..], 1);
        for (int x = 0; x < 8; x++)
        {
            block[x] += 32;
            Turn(block[x..], 8);
            for (int y = 0; y < 8; y++)
                Add(ref target[y * stride + x], block[y * 8 + x] >> 6, most);
        }

        block.Clear();
    }

    private static void Turn(Span<int> v, int step)
    {
        int v0 = v[0],
            v1 = v[step],
            v2 = v[2 * step],
            v3 = v[3 * step],
            v4 = v[4 * step],
            v5 = v[5 * step],
            v6 = v[6 * step],
            v7 = v[7 * step],
            a0 = v0 + v4,
            a2 = v0 - v4,
            a4 = (v2 >> 1) - v6,
            a6 = v2 + (v6 >> 1),
            b0 = a0 + a6,
            b2 = a2 + a4,
            b4 = a2 - a4,
            b6 = a0 - a6,
            a1 = v5 - v3 - v7 - (v7 >> 1),
            a3 = v1 + v7 - v3 - (v3 >> 1),
            a5 = v7 - v1 + v5 + (v5 >> 1),
            a7 = v3 + v5 + v1 + (v1 >> 1),
            b1 = a1 + (a7 >> 2),
            b7 = a7 - (a1 >> 2),
            b3 = a3 + (a5 >> 2),
            b5 = (a3 >> 2) - a5;
        v[0] = b0 + b7;
        v[step] = b2 + b5;
        v[2 * step] = b4 + b3;
        v[3 * step] = b6 + b1;
        v[4 * step] = b6 - b1;
        v[5 * step] = b4 - b3;
        v[6 * step] = b2 - b5;
        v[7 * step] = b0 - b7;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Add(ref ushort sample, int value, int most) => sample = (ushort)Math.Clamp(sample + value, 0, most);

    /// <summary>
    /// Adds a block that was kept without loss, and clears it. With a step each sample follows from the one that far before it,
    /// and what was predicted holds only for the first ones, if these begin.
    /// </summary>
    internal static void AddPlain(
        Span<ushort> plane,
        int at,
        int stride,
        Span<int> block,
        int size,
        int step,
        bool begins,
        int most
    )
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int to = at + y * stride + x,
                    from = begins && (step == 1 ? x : y) == 0 ? to : to - step;
                plane[to] = (ushort)Math.Clamp(plane[from] + block[y * size + x], 0, most);
            }
        }

        block[..(size * size)].Clear();
    }

    /// <summary>Turns the first coefficients of 16 blocks, which stand row by row (8.5.10).</summary>
    internal static void TurnFirst(Span<int> firsts, int scale)
    {
        Hadamard(firsts, 1, 4);
        Hadamard(firsts, 4, 1);
        for (int i = 0; i < 16; i++)
            firsts[i] = firsts[i] * scale + 32 >> 6;
    }

    private static void Hadamard(Span<int> v, int step, int next)
    {
        for (int i = 0; i < 4; i++, v = v[(i < 4 ? next : 0)..])
        {
            int a = v[0] + v[step],
                b = v[0] - v[step],
                c = v[2 * step] + v[3 * step],
                d = v[2 * step] - v[3 * step];
            // The rows of the matrix are 1 1 1 1, 1 1 -1 -1, 1 -1 -1 1 and 1 -1 1 -1.
            (v[0], v[step], v[2 * step], v[3 * step]) = (a + c, a - c, b - d, b + d);
        }
    }

    /// <summary>Turns those of the four blocks of a colour (8.5.11).</summary>
    internal static void TurnFour(Span<int> firsts, int scale)
    {
        int a = firsts[0] + firsts[1],
            b = firsts[0] - firsts[1],
            c = firsts[2] + firsts[3],
            d = firsts[2] - firsts[3];
        firsts[0] = (a + c) * scale >> 5;
        firsts[1] = (b + d) * scale >> 5;
        firsts[2] = (a - c) * scale >> 5;
        firsts[3] = (b - d) * scale >> 5;
    }

    /// <summary>Turns those of the eight blocks of a colour that is as high as the brightness; they stand row by row.</summary>
    internal static void TurnEight(Span<int> firsts, int scale)
    {
        Hadamard2(firsts);
        Hadamard2(firsts[1..]);
        for (int i = 0; i < 8; i += 2)
        {
            int a = firsts[i],
                b = firsts[i + 1];
            firsts[i] = (a + b) * scale + 32 >> 6;
            firsts[i + 1] = (a - b) * scale + 32 >> 6;
        }

        static void Hadamard2(Span<int> v)
        {
            int a = v[0] + v[2],
                b = v[0] - v[2],
                c = v[4] + v[6],
                d = v[4] - v[6];
            (v[0], v[2], v[4], v[6]) = (a + c, a - c, b - d, b + d);
        }
    }
}
