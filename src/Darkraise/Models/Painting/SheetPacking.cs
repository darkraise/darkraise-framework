using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Painting;

/// <summary>Finds places for pieces on a square sheet, measured in cells of a few texels, so that empty cells lie between any two.</summary>
[Experimental("DRMODEL001")]
internal sealed class SheetPacking
{
    /// <summary>The empty cells between two pieces: as wide as a sample of the sheet's half and quarter size reaches.</summary>
    public const int Gap = 2;

    private readonly int _side;
    private readonly int _words;

    /// <summary>A bit for every cell that is taken, with a gap round the sheet.</summary>
    private readonly ulong[] _taken;

    private readonly bool[] _hasAny;

    /// <param name="cells">The cells of a side.</param>
    public SheetPacking(int cells)
    {
        _side = cells + (2 * Gap);
        _words = (_side + 63) / 64;
        _taken = new ulong[_side * _words];
        _hasAny = new bool[_side];
    }

    /// <summary>Puts a piece into the first free place from the top, the leftmost of its row.</summary>
    /// <param name="cells">The cells it covers, row by row.</param>
    /// <param name="width">The cells of a row.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The place of its first cell, or null when there is none.</returns>
    public (int X, int Y)? Put(byte[] cells, int width, CancellationToken cancellationToken)
    {
        int height = cells.Length / width;
        // The gap has to be free on every side.
        (int wide, int high) = (width + (2 * Gap), height + (2 * Gap));
        if (wide > _side || high > _side)
            return null;
        List<(int Row, int From, int Length)> runs = Runs(cells, width, height);
        Span<ulong> blocked = stackalloc ulong[_words];
        Span<ulong> spread = stackalloc ulong[_words];
        for (int y = 0; y + high <= _side; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            blocked.Clear();
            SetFrom(blocked, _side - wide + 1);
            bool isFull = false;
            foreach ((int row, int from, int length) in runs)
            {
                if (!_hasAny[y + row])
                    continue;
                ShiftDown(_taken.AsSpan((y + row) * _words, _words), from, spread);
                int have = 1;
                for (; have * 2 <= length; have *= 2)
                    OrShifted(spread, have);
                if (have < length)
                    OrShifted(spread, length - have);
                ulong all = ulong.MaxValue;
                for (int i = 0; i < _words; i++)
                    all &= blocked[i] |= spread[i];
                isFull = all == ulong.MaxValue;
                if (isFull)
                    break;
            }

            if (isFull)
                continue;
            int x = 0;
            while (blocked[x / 64] == ulong.MaxValue)
                x += 64;
            x += BitOperations.TrailingZeroCount(~blocked[x / 64]);
            Take(cells, width, height, x + Gap, y + Gap);
            return (x, y);
        }

        return null;
    }

    private void Take(byte[] cells, int width, int height, int left, int top)
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (cells[(y * width) + x] == 0)
                    continue;
                _taken[((top + y) * _words) + ((left + x) / 64)] |= 1UL << ((left + x) % 64);
                _hasAny[top + y] = true;
            }
        }
    }

    /// <summary>The stretches of cells that have to be free, those round the piece included.</summary>
    private static List<(int Row, int From, int Length)> Runs(byte[] cells, int width, int height)
    {
        var runs = new List<(int, int, int)>();
        for (int row = 0; row < height + (2 * Gap); row++)
        {
            int from = -1;
            for (int x = 0; x <= width + (2 * Gap); x++)
            {
                bool isNear = x < width + (2 * Gap) && IsNear(x, row);
                if (isNear && from < 0)
                    from = x;
                if (!isNear && from >= 0)
                {
                    runs.Add((row, from, x - from));
                    from = -1;
                }
            }
        }

        return runs;

        bool IsNear(int x, int row)
        {
            for (int dy = -2 * Gap; dy <= 0; dy++)
            for (int dx = -2 * Gap; dx <= 0; dx++)
                if ((uint)(row + dy) < (uint)height && (uint)(x + dx) < (uint)width && cells[((row + dy) * width) + x + dx] != 0)
                    return true;
            return false;
        }
    }

    private static void SetFrom(Span<ulong> bits, int first)
    {
        for (int i = 0; i < bits.Length; i++)
        {
            int start = first - (i * 64);
            bits[i] =
                start <= 0 ? ulong.MaxValue
                : start >= 64 ? 0
                : ulong.MaxValue << start;
        }
    }

    private static void ShiftDown(ReadOnlySpan<ulong> from, int by, Span<ulong> to)
    {
        (int words, int bits) = (by / 64, by % 64);
        for (int i = 0; i < to.Length; i++)
        {
            ulong low = i + words < from.Length ? from[i + words] : 0;
            ulong high = i + words + 1 < from.Length ? from[i + words + 1] : 0;
            to[i] = bits == 0 ? low : (low >> bits) | (high << (64 - bits));
        }
    }

    private static void OrShifted(Span<ulong> values, int by)
    {
        (int words, int bits) = (by / 64, by % 64);
        for (int i = 0; i + words < values.Length; i++)
        {
            ulong low = values[i + words];
            ulong high = i + words + 1 < values.Length ? values[i + words + 1] : 0;
            values[i] |= bits == 0 ? low : (low >> bits) | (high << (64 - bits));
        }
    }
}
