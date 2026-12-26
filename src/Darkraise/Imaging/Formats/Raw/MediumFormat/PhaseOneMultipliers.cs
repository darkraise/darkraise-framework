// Origin: https://dechifro.org/dcraw/dcraw.c (phase_one_correct)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Correction;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>A gain for each quarter of the sensor.</summary>
internal sealed class PhaseOneMultipliers : RawCorrection
{
    private readonly float[] _gains;
    private readonly int _splitColumn;
    private readonly int _splitRow;

    private PhaseOneMultipliers(float[] gains, PhaseOneDirectory file)
    {
        _gains = gains;
        _splitColumn = file.SplitColumn;
        _splitRow = file.SplitRow;
    }

    public static PhaseOneMultipliers Read(PhaseOneBlock block, long at, PhaseOneDirectory file) =>
        new([1 + block.F32(at + 16), 1 + block.F32(at + 40), 1 + block.F32(at + 56), 1 + block.F32(at + 72)], file);

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        CorrectionRows.Run(
            picture.Height,
            context,
            y =>
            {
                Span<ushort> row = picture.Row(y);
                int quadrant = y >= _splitRow ? 2 : 0;
                Multiply(row[.._splitColumn], _gains[quadrant]);
                Multiply(row[_splitColumn..], _gains[quadrant + 1]);
            }
        );
        return picture;
    }

    private static void Multiply(Span<ushort> row, float gain)
    {
        for (int x = 0; x < row.Length; x++)
            row[x] = PhaseOneSamples.Clip(gain * row[x]);
    }
}
