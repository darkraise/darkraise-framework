// Origin: https://github.com/erich666/GraphicsGems/blob/aed3c42de96bb34c6ed5d517040a86c93ff9e5f1/gemsii/quantizer.c
// Version: Wu's quantizer v. 2 (Graphics Gems II, 1991), ported to C#.
// Licence: Graphics Gems licence (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>
/// Xiaolin Wu's colour quantizer: greedy orthogonal bipartition of a 32-level RGB histogram, each cut chosen to
/// minimise the summed variance of the two boxes, aided by cumulative moment tables.
/// </summary>
internal static class GifWuQuantizer
{
    private const int Side = 33;

    private const int Plane = Side * Side;

    private const int Cells = Side * Side * Side;

    private enum Direction
    {
        Red,
        Green,
        Blue,
    }

    // Bounds are exclusive below and inclusive above, in histogram cells 0-32.
    private struct Box
    {
        public int R0,
            R1,
            G0,
            G1,
            B0,
            B1,
            Volume;
    }

    private sealed class Moments
    {
        public readonly long[] Weight = new long[Cells];
        public readonly long[] Red = new long[Cells];
        public readonly long[] Green = new long[Cells];
        public readonly long[] Blue = new long[Cells];

        // The gem accumulates the squares in float; a long keeps every moment exact on every platform.
        public readonly long[] Squares = new long[Cells];
    }

    /// <summary>Reduces a histogram of distinct colours to at most <paramref name="entries"/> by Wu's method.</summary>
    /// <param name="colours">The distinct colours and their pixel counts.</param>
    /// <param name="entries">The most palette entries, 1 to 256.</param>
    /// <param name="cancellationToken">Checked before each cut.</param>
    /// <returns>The palette and each colour's entry; the colours themselves, in input order, when they fit.</returns>
    public static GifReduction Reduce(
        ReadOnlySpan<GifColorCount> colours,
        int entries,
        CancellationToken cancellationToken = default
    )
    {
        GifQuantizer.CheckEntries(entries);
        if (colours.Length <= entries)
            return GifQuantizer.Keep(colours);

        var m = new Moments();
        Histogram(colours, m);
        Cumulate(m);

        var cube = new Box[entries];
        var variance = new float[entries];
        cube[0] = new Box
        {
            R1 = 32,
            G1 = 32,
            B1 = 32,
        };
        int count = entries;
        int next = 0;
        for (int i = 1; i < entries; ++i)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Cut(ref cube[next], ref cube[i], m))
            {
                // The volume test keeps a one-cell box from being cut again.
                variance[next] = cube[next].Volume > 1 ? Variance(cube[next], m) : 0f;
                variance[i] = cube[i].Volume > 1 ? Variance(cube[i], m) : 0f;
            }
            else
            {
                variance[next] = 0f;
                i--;
            }

            next = 0;
            float temp = variance[0];
            for (int k = 1; k <= i; ++k)
            {
                if (variance[k] > temp)
                {
                    temp = variance[k];
                    next = k;
                }
            }

            if (temp <= 0f)
            {
                count = i + 1;
                break;
            }
        }

        var tag = new byte[Cells];
        var palette = new byte[count * 3];
        for (int k = 0; k < count; ++k)
        {
            Mark(cube[k], (byte)k, tag);
            long weight = Volume(cube[k], m.Weight);
            if (weight != 0)
            {
                palette[k * 3] = (byte)(Volume(cube[k], m.Red) / weight);
                palette[(k * 3) + 1] = (byte)(Volume(cube[k], m.Green) / weight);
                palette[(k * 3) + 2] = (byte)(Volume(cube[k], m.Blue) / weight);
            }
        }

        var assignment = new Dictionary<uint, byte>(colours.Length);
        foreach (GifColorCount colour in colours)
            assignment[colour.Rgb] = tag[CellOf(colour.Rgb)];
        return new GifReduction(palette, count, assignment);
    }

    private static int CellOf(uint rgb) =>
        ((((int)(rgb >> 16) & 0xFF) >> 3) + 1) * Plane
        + ((((int)(rgb >> 8) & 0xFF) >> 3) + 1) * Side
        + ((int)(rgb & 0xFF) >> 3)
        + 1;

    private static void Histogram(ReadOnlySpan<GifColorCount> colours, Moments m)
    {
        foreach (GifColorCount colour in colours)
        {
            long r = (colour.Rgb >> 16) & 0xFF,
                g = (colour.Rgb >> 8) & 0xFF,
                b = colour.Rgb & 0xFF;
            long n = colour.Count;
            int cell = CellOf(colour.Rgb);
            m.Weight[cell] += n;
            m.Red[cell] += r * n;
            m.Green[cell] += g * n;
            m.Blue[cell] += b * n;
            m.Squares[cell] += ((r * r) + (g * g) + (b * b)) * n;
        }
    }

    // Turns the histogram into cumulative moments, so the sum over any box is eight lookups.
    private static void Cumulate(Moments m)
    {
        Span<long> area = stackalloc long[Side];
        Span<long> areaR = stackalloc long[Side];
        Span<long> areaG = stackalloc long[Side];
        Span<long> areaB = stackalloc long[Side];
        Span<long> area2 = stackalloc long[Side];
        for (int r = 1; r <= 32; ++r)
        {
            area.Clear();
            areaR.Clear();
            areaG.Clear();
            areaB.Clear();
            area2.Clear();
            for (int g = 1; g <= 32; ++g)
            {
                long line = 0,
                    lineR = 0,
                    lineG = 0,
                    lineB = 0,
                    line2 = 0;
                for (int b = 1; b <= 32; ++b)
                {
                    int ind1 = (r * Plane) + (g * Side) + b;
                    line += m.Weight[ind1];
                    lineR += m.Red[ind1];
                    lineG += m.Green[ind1];
                    lineB += m.Blue[ind1];
                    line2 += m.Squares[ind1];
                    area[b] += line;
                    areaR[b] += lineR;
                    areaG[b] += lineG;
                    areaB[b] += lineB;
                    area2[b] += line2;
                    int ind2 = ind1 - Plane;
                    m.Weight[ind1] = m.Weight[ind2] + area[b];
                    m.Red[ind1] = m.Red[ind2] + areaR[b];
                    m.Green[ind1] = m.Green[ind2] + areaG[b];
                    m.Blue[ind1] = m.Blue[ind2] + areaB[b];
                    m.Squares[ind1] = m.Squares[ind2] + area2[b];
                }
            }
        }
    }

    private static long At(long[] mmt, int r, int g, int b) => mmt[(r * Plane) + (g * Side) + b];

    private static long Volume(in Box cube, long[] mmt) =>
        At(mmt, cube.R1, cube.G1, cube.B1)
        - At(mmt, cube.R1, cube.G1, cube.B0)
        - At(mmt, cube.R1, cube.G0, cube.B1)
        + At(mmt, cube.R1, cube.G0, cube.B0)
        - At(mmt, cube.R0, cube.G1, cube.B1)
        + At(mmt, cube.R0, cube.G1, cube.B0)
        + At(mmt, cube.R0, cube.G0, cube.B1)
        - At(mmt, cube.R0, cube.G0, cube.B0);

    // The part of Volume that does not depend on the upper bound along dir.
    private static long Bottom(in Box cube, Direction dir, long[] mmt) =>
        dir switch
        {
            Direction.Red => -At(mmt, cube.R0, cube.G1, cube.B1)
                + At(mmt, cube.R0, cube.G1, cube.B0)
                + At(mmt, cube.R0, cube.G0, cube.B1)
                - At(mmt, cube.R0, cube.G0, cube.B0),
            Direction.Green => -At(mmt, cube.R1, cube.G0, cube.B1)
                + At(mmt, cube.R1, cube.G0, cube.B0)
                + At(mmt, cube.R0, cube.G0, cube.B1)
                - At(mmt, cube.R0, cube.G0, cube.B0),
            _ => -At(mmt, cube.R1, cube.G1, cube.B0)
                + At(mmt, cube.R1, cube.G0, cube.B0)
                + At(mmt, cube.R0, cube.G1, cube.B0)
                - At(mmt, cube.R0, cube.G0, cube.B0),
        };

    // The rest of Volume, with pos as the upper bound along dir.
    private static long Top(in Box cube, Direction dir, int pos, long[] mmt) =>
        dir switch
        {
            Direction.Red => At(mmt, pos, cube.G1, cube.B1)
                - At(mmt, pos, cube.G1, cube.B0)
                - At(mmt, pos, cube.G0, cube.B1)
                + At(mmt, pos, cube.G0, cube.B0),
            Direction.Green => At(mmt, cube.R1, pos, cube.B1)
                - At(mmt, cube.R1, pos, cube.B0)
                - At(mmt, cube.R0, pos, cube.B1)
                + At(mmt, cube.R0, pos, cube.B0),
            _ => At(mmt, cube.R1, cube.G1, pos)
                - At(mmt, cube.R1, cube.G0, pos)
                - At(mmt, cube.R0, cube.G1, pos)
                + At(mmt, cube.R0, cube.G0, pos),
        };

    // The box's weighted variance, times the pixel count.
    private static float Variance(in Box cube, Moments m)
    {
        float dr = Volume(cube, m.Red),
            dg = Volume(cube, m.Green),
            db = Volume(cube, m.Blue);
        float xx = Volume(cube, m.Squares);
        float result = xx - (((dr * dr) + (dg * dg) + (db * db)) / Volume(cube, m.Weight));
        return MathF.Abs(result);
    }

    // The sum of squares terms are the same wherever the box is cut, so the cut maximises the other term instead.
    private static float Maximize(
        in Box cube,
        Direction dir,
        int first,
        int last,
        out int cut,
        long wholeR,
        long wholeG,
        long wholeB,
        long wholeW,
        Moments m
    )
    {
        long baseR = Bottom(cube, dir, m.Red),
            baseG = Bottom(cube, dir, m.Green),
            baseB = Bottom(cube, dir, m.Blue),
            baseW = Bottom(cube, dir, m.Weight);
        float max = 0f;
        cut = -1;
        for (int i = first; i < last; ++i)
        {
            long halfR = baseR + Top(cube, dir, i, m.Red),
                halfG = baseG + Top(cube, dir, i, m.Green),
                halfB = baseB + Top(cube, dir, i, m.Blue),
                halfW = baseW + Top(cube, dir, i, m.Weight);
            if (halfW == 0)
                continue;
            float temp = (((float)halfR * halfR) + ((float)halfG * halfG) + ((float)halfB * halfB)) / halfW;

            halfR = wholeR - halfR;
            halfG = wholeG - halfG;
            halfB = wholeB - halfB;
            halfW = wholeW - halfW;
            if (halfW == 0)
                continue;
            temp += (((float)halfR * halfR) + ((float)halfG * halfG) + ((float)halfB * halfB)) / halfW;

            if (temp > max)
            {
                max = temp;
                cut = i;
            }
        }
        return max;
    }

    private static bool Cut(ref Box set1, ref Box set2, Moments m)
    {
        long wholeR = Volume(set1, m.Red),
            wholeG = Volume(set1, m.Green),
            wholeB = Volume(set1, m.Blue),
            wholeW = Volume(set1, m.Weight);

        float maxR = Maximize(set1, Direction.Red, set1.R0 + 1, set1.R1, out int cutR, wholeR, wholeG, wholeB, wholeW, m);
        float maxG = Maximize(set1, Direction.Green, set1.G0 + 1, set1.G1, out int cutG, wholeR, wholeG, wholeB, wholeW, m);
        float maxB = Maximize(set1, Direction.Blue, set1.B0 + 1, set1.B1, out int cutB, wholeR, wholeG, wholeB, wholeW, m);

        Direction dir;
        if (maxR >= maxG && maxR >= maxB)
        {
            dir = Direction.Red;
            if (cutR < 0)
                return false;
        }
        else if (maxG >= maxR && maxG >= maxB)
        {
            dir = Direction.Green;
        }
        else
        {
            dir = Direction.Blue;
        }

        set2.R1 = set1.R1;
        set2.G1 = set1.G1;
        set2.B1 = set1.B1;
        switch (dir)
        {
            case Direction.Red:
                set2.R0 = set1.R1 = cutR;
                set2.G0 = set1.G0;
                set2.B0 = set1.B0;
                break;
            case Direction.Green:
                set2.G0 = set1.G1 = cutG;
                set2.R0 = set1.R0;
                set2.B0 = set1.B0;
                break;
            default:
                set2.B0 = set1.B1 = cutB;
                set2.R0 = set1.R0;
                set2.G0 = set1.G0;
                break;
        }

        set1.Volume = (set1.R1 - set1.R0) * (set1.G1 - set1.G0) * (set1.B1 - set1.B0);
        set2.Volume = (set2.R1 - set2.R0) * (set2.G1 - set2.G0) * (set2.B1 - set2.B0);
        return true;
    }

    private static void Mark(in Box cube, byte label, byte[] tag)
    {
        for (int r = cube.R0 + 1; r <= cube.R1; ++r)
        {
            for (int g = cube.G0 + 1; g <= cube.G1; ++g)
            {
                for (int b = cube.B0 + 1; b <= cube.B1; ++b)
                    tag[(r * Plane) + (g * Side) + b] = label;
            }
        }
    }
}
