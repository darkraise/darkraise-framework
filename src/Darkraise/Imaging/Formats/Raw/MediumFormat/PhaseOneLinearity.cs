// Origin: https://dechifro.org/dcraw/dcraw.c (phase_one_correct)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>
/// Correction 0x412: what is added to a sample grows with its row, by a rate that is looked up in the knots of the two nearest
/// of some columns.
/// </summary>
internal sealed class PhaseOneLinearity : RawCorrection
{
    private const int HeadBytes = 38;

    private readonly int _knots;
    private readonly int _columns;
    private readonly float[] _rates;
    private readonly ushort[] _levels;

    // The largest level of a column up to each knot: with it a search finds the first knot above a sample by halves, also
    // where a file's levels do not rise.
    private readonly ushort[] _reached;

    private PhaseOneLinearity(int knots, int columns, float[] rates, ushort[] levels)
    {
        _knots = knots;
        _columns = columns;
        _rates = rates;
        _levels = levels;
        _reached = new ushort[levels.Length];
        for (int i = 0; i < levels.Length; i++)
            _reached[i] = i % knots == 0 ? levels[i] : Math.Max(_reached[i - 1], levels[i]);
    }

    /// <summary>Reads a table. The file has a second one after it, whose first column goes on where the first table ends.</summary>
    /// <exception cref="MalformedFileException">It is empty or not in the block.</exception>
    public static PhaseOneLinearity Read(PhaseOneBlock block, long at)
    {
        Span<int> head = stackalloc int[5];
        for (int i = 0; i < head.Length; i++)
            head[i] = (int)(block.U32(at + i * sizeof(uint)) & 0x7FFF);

        long first = (long)head[1] * head[3];
        long count = first + (long)head[2] * head[4];
        if (first == 0)
            throw new MalformedFileException("The Phase One file's table of linearity is empty.");

        block.Part(at, HeadBytes + count * (sizeof(float) + sizeof(ushort)));
        int needed = (int)Math.Min(count, first + head[1]);
        float[] rates = AllocationHook.Allocate<float>(needed);
        ushort[] levels = AllocationHook.Allocate<ushort>(needed);
        for (int i = 0; i < needed; i++)
        {
            rates[i] = block.F32(at + HeadBytes + (long)i * sizeof(float));
            levels[i] = block.U16(at + HeadBytes + count * sizeof(float) + (long)i * sizeof(ushort));
        }

        return new PhaseOneLinearity(head[1], head[3], rates, levels);
    }

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        CorrectionRows.Run(
            picture.Height,
            context,
            y =>
            {
                Span<ushort> row = picture.Row(y);
                for (int x = 0; x < row.Length; x++)
                {
                    float across = (float)x * _columns / row.Length;
                    int column = (int)across;
                    across -= column;
                    float half = row[x] * 0.5f;
                    float rate = Rate(column, half) * (1 - across) + Rate(column + 1, half) * across;
                    row[x] = PhaseOneSamples.Clip((rate * y + half) * 2);
                }
            }
        );
        return picture;
    }

    private float Rate(int column, float half)
    {
        if ((column + 1) * (long)_knots > _levels.Length)
            column = _columns - 1;

        int start = column * _knots;
        ReadOnlySpan<ushort> reached = _reached.AsSpan(start, _knots);
        (int low, int high) = (0, _knots);
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (half < reached[middle])
                high = middle;
            else
                low = middle + 1;
        }

        if (low == 0)
            return _rates[start];
        if (low == _knots)
            return _rates[start + _knots - 1];

        int at = start + low;
        float below = (_levels[at] - half) / (_levels[at] - _levels[at - 1]);
        return _rates[at - 1] * below + _rates[at] * (1 - below);
    }
}
