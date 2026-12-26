// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Nikon;

/// <summary>The lit part of Nikon's sensors, by model: the files do not state it.</summary>
internal static class NikonArea
{
    /// <summary>The lit part of a stored picture; all of it for a model with no rule or a picture too small for its rule.</summary>
    /// <param name="model">The model without the maker's name.</param>
    /// <param name="width">The stored columns.</param>
    /// <param name="height">The stored rows.</param>
    /// <param name="spareColumns">Columns that a compressed form stores after the picture's.</param>
    public static RectI Read(string model, int width, int height, int spareColumns)
    {
        (int left, int columns, int rows) = Dark(model, width);
        columns += spareColumns;
        return columns < width && rows < height
            ? new RectI(left, 0, width - columns, height - rows)
            : new RectI(0, 0, width, height);
    }

    // The first lit column, and the dark columns, those at the left among them, and rows.
    private static (int Left, int Columns, int Rows) Dark(string model, int width) =>
        model switch
        {
            "D1X" => (0, 4, 0),
            "D40X" or "D60" or "D80" or "D3000" => (0, 4, 3),
            "D3" or "D3S" or "D700" => (2, 4, 0),
            "D3100" => (6, 28, 0),
            "D5000" or "D90" => (0, 42, 0),
            "D5100" or "D7000" or "COOLPIX A" => (0, 44, 0),
            "D3200" or "D600" or "D610" or "D800" or "D800E" => (0, 46, 0),
            "D4" or "Df" => (2, 52, 0),
            "D200" => (1, 4, 0),
            "D2H" or "D2Hs" => (6, 14, 0),
            "D2X" or "D2Xs" => (0, width == 3264 ? 32 : 8, 0),
            "D300" or "D300S" => (0, 32, 0),
            "D40" or "D50" or "D70" or "D70s" => (0, 1, 0),
            _ when model.StartsWith("1 ", StringComparison.Ordinal) => (0, 0, 2),
            _ => default,
        };
}
