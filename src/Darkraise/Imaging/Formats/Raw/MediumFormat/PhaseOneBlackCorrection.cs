// Origin: https://dechifro.org/dcraw/dcraw.c (phase_one_load_raw_c, phase_one_correct)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Correction;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>Takes a Phase One file's black off, and adds what it states for each half of a row and of a column.</summary>
internal sealed class PhaseOneBlackCorrection : RawCorrection
{
    private readonly int _black;
    private readonly short[]? _rows;
    private readonly short[]? _columns;
    private readonly int _splitColumn;
    private readonly int _splitRow;

    private readonly long _heldBytes;

    private PhaseOneBlackCorrection(PhaseOneDirectory file)
    {
        _black = file.Black;
        _splitColumn = file.SplitColumn;
        _splitRow = file.SplitRow;
        // LibRaw takes only the black level off format 6 (Sv2), although the IQ180 stores both tables.
        bool hasTables = file.Format != 6;
        _rows = !hasTables || file.RowBlacks == 0 ? null : file.ReadWords(file.RowBlacks, file.Height * 2);
        _columns = !hasTables || file.ColumnBlacks == 0 ? null : file.ReadWords(file.ColumnBlacks, file.Width * 2);
        _heldBytes = file.CorrectionsLength + ((_rows?.Length ?? 0L) + (_columns?.Length ?? 0L)) * sizeof(short);
    }

    /// <summary>Reads the file's two tables.</summary>
    public static PhaseOneBlackCorrection Read(PhaseOneDirectory file) => new(file);

    // The other corrections read the block of the file's corrections, which is held once; this one is always the first.
    public override long ExtraBytes(int width, int height, int channels) => _heldBytes;

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        CorrectionRows.Run(
            picture.Height,
            context,
            y =>
            {
                Span<ushort> row = picture.Row(y);
                int half = y >= _splitRow ? 1 : 0;
                Take(row[.._splitColumn], (_rows?[y * 2] ?? 0) - _black, _columns.AsSpan(), half);
                Take(
                    row[_splitColumn..],
                    (_rows?[y * 2 + 1] ?? 0) - _black,
                    _columns is null ? [] : _columns.AsSpan(_splitColumn * 2),
                    half
                );
            }
        );
        return picture;
    }

    private static void Take(Span<ushort> row, int add, ReadOnlySpan<short> columns, int half)
    {
        if (columns.IsEmpty)
        {
            for (int x = 0; x < row.Length; x++)
                row[x] = (ushort)Math.Clamp(row[x] + add, 0, ushort.MaxValue);
            return;
        }

        for (int x = 0; x < row.Length; x++)
            row[x] = (ushort)Math.Clamp(row[x] + add + columns[x * 2 + half], 0, ushort.MaxValue);
    }
}
