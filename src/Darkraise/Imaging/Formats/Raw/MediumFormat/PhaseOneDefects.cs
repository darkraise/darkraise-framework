// Origin: https://dechifro.org/dcraw/dcraw.c (phase_one_correct)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>The sensor's defects a Phase One file lists: single samples and whole columns, made from their neighbours.</summary>
internal sealed class PhaseOneDefects : RawCorrection
{
    private const int EntryBytes = 8;
    private const int BadSample = 129;
    private const int EntriesPerCheck = 4096;

    // The distances of neighbours, as column and row: eight around a green sample beside red, and eight of its own colour
    // around any other.
    private static ReadOnlySpan<sbyte> Distances =>
        [-1, -1, 1, -1, -1, 1, 1, 1, 0, -2, -2, 0, 2, 0, 0, 2, -2, -2, 2, -2, -2, 2, 2, 2];

    private readonly PhaseOneBlock _block;
    private readonly long _at;
    private readonly int _count;
    private readonly PhaseOneDirectory _file;

    private PhaseOneDefects(PhaseOneBlock block, long at, int count, PhaseOneDirectory file)
    {
        _block = block;
        _at = at;
        _count = count;
        _file = file;
    }

    /// <summary>How many whole columns the list names.</summary>
    public int Columns { get; private set; }

    /// <summary>Checks a list of defects and counts its columns.</summary>
    /// <exception cref="MalformedFileException">It lies outside the block.</exception>
    public static PhaseOneDefects Read(
        PhaseOneBlock block,
        long at,
        uint length,
        PhaseOneDirectory file,
        CancellationToken cancellationToken
    )
    {
        block.Part(at, length);
        var defects = new PhaseOneDefects(block, at, (int)(length / EntryBytes), file);
        for (int i = 0; i < defects._count; i++)
        {
            if (i % EntriesPerCheck == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (IsColumn(defects.Entry(i).Kind))
                defects.Columns++;
        }

        return defects;
    }

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        // In the order of the list and on one thread, for a defect may be the neighbour of another.
        for (int i = 0; i < _count; i++)
        {
            if (i % EntriesPerCheck == 0)
                context.CancellationToken.ThrowIfCancellationRequested();
            (int column, int row, int kind) = Entry(i);
            if (column >= picture.Width)
                continue;
            if (IsColumn(kind))
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                FixColumn(picture, column);
            }
            else if (kind == BadSample && row < picture.Height)
            {
                FixSample(picture, column, row);
            }
        }

        return picture;
    }

    private static bool IsColumn(int kind) => kind is 131 or 137;

    private (int Column, int Row, int Kind) Entry(int index)
    {
        long at = _at + (long)index * EntryBytes;
        return (_block.U16(at), _block.U16(at + 2), _block.U16(at + 4));
    }

    // The mean of those neighbours that are in the frame.
    private void FixSample(RawPicture picture, int x, int y)
    {
        ReadOnlySpan<sbyte> distances = Distances.Slice(_file.ColorAt(x, y) == 1 ? 0 : 8, 16);
        int sum = 0;
        int count = 0;
        for (int i = 0; i < distances.Length; i += 2)
        {
            int column = x + distances[i];
            int row = y + distances[i + 1];
            if ((uint)column >= (uint)picture.Width || (uint)row >= (uint)picture.Height)
                continue;
            sum += picture.Row(row)[column];
            count++;
        }

        if (count != 0)
            picture.Row(y)[x] = (ushort)((sum + count / 2) / count);
    }

    // Green beside red: the mean of the diagonal neighbours without the one furthest from it. The others: a weighted mean of
    // the six nearest of their colour that lie in other columns. A neighbour outside the frame counts as 0.
    private void FixColumn(RawPicture picture, int x)
    {
        Span<int> values = stackalloc int[4];
        for (int y = 0; y < picture.Height; y++)
        {
            double value;
            if (_file.ColorAt(x, y) == 1)
            {
                int sum = 0;
                for (int i = 0; i < values.Length; i++)
                    sum += values[i] = At(picture, x + Distances[i * 2], y + Distances[i * 2 + 1]);

                int furthest = 0;
                for (int i = 1; i < values.Length; i++)
                {
                    if (Math.Abs(values[furthest] * 4 - sum) < Math.Abs(values[i] * 4 - sum))
                        furthest = i;
                }

                value = (sum - values[furthest]) / 3.0 + 0.5;
            }
            else
            {
                int sum = 0;
                for (int i = 8; i < 12; i++)
                    sum += At(picture, x + Distances[i * 2], y + Distances[i * 2 + 1]);
                value = 0.5 + sum * 0.0732233 + (At(picture, x - 2, y) + At(picture, x + 2, y)) * 0.3535534;
            }

            picture.Row(y)[x] = (ushort)Math.Min((int)value, ushort.MaxValue);
        }
    }

    private static int At(RawPicture picture, int x, int y) =>
        (uint)x < (uint)picture.Width && (uint)y < (uint)picture.Height ? picture.Row(y)[x] : 0;
}
