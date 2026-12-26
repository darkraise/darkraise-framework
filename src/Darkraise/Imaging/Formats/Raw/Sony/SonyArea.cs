// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Sony;

/// <summary>The lit part of Sony's sensors, by the size of the stored picture: the older files do not state it.</summary>
internal static class SonyArea
{
    /// <summary>The lit part of a stored picture; all of it for a size with no rule. It starts at the picture's corner.</summary>
    public static RectI Read(string model, int width, int height)
    {
        (int columns, int rows) = Dark(model, width, height);
        return columns < width && rows < height
            ? new RectI(0, 0, width - columns, height - rows)
            : new RectI(0, 0, width, height);
    }

    private static (int Columns, int Rows) Dark(string model, int width, int height) =>
        width switch
        {
            // The small picture of the full-frame cameras with an S.
            2816 when model.StartsWith("ILCE-7S", StringComparison.Ordinal) => (32, 0),
            3984 => (59, 0),
            4288 => (32, 0),
            4600 when model == "DSLR-A350" => (0, 4),
            4928 when height < 3280 => (8, 0),
            5504 => (height > 3664 ? 8 : 32, 0),
            6048 when model.Contains("RX1", StringComparison.Ordinal) || model.Contains("A99", StringComparison.Ordinal) => (
                30,
                0
            ),
            6048 => (24, 0),
            7392 => (30, 0),
            8000 or 9600 => (32, 0),
            _ => default,
        };
}
