// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Pentax;

/// <summary>The lit part of a Pentax sensor and its arrangement, which the files do not state.</summary>
internal static class PentaxSensor
{
    /// <param name="model">The model without the maker's name; a Samsung GX is told by its size.</param>
    /// <param name="width">The width of the stored picture.</param>
    /// <param name="height">The height of the stored picture.</param>
    /// <returns>The active area in frame coordinates, and the mosaic at its corner.</returns>
    public static (RectI ActiveArea, RawMosaic Mosaic) Find(string model, int width, int height)
    {
        RectI? area = (width, height) switch
        {
            _ when Is("*ist DS") && height > 2 => new RectI(0, 0, width, height - 2),

            // K10D and GX10, K20D and GX20
            (3936, 2624) => new RectI(0, 0, 3896, 2616),
            (4864, 3136) => new RectI(0, 0, 4688, 3124),
            (_, 2868) when Is("K-r") || Is("K-x") => new RectI(0, 0, 4309, 2868),
            (_, 3136) when Is("K-7") => new RectI(0, 2, 4684, 3122),
            (_, 3284) when IsLike("K-5") => new RectI(10, 0, 4950, 3284),
            (_, 3300) when IsLike("K-50") => new RectI(0, 12, 4952, 3288),
            (_, 3664) when IsLike("K-S") => new RectI(0, 0, 5492, 3664),
            (_, 4032) when Is("K-3") => new RectI(4, 0, 6040, 4032),
            // Not dcraw's: a K-3 II's file has the same lit columns as a K-3's.
            _ when Is("K-3 II") => new RectI(4, 0, 6040, height),
            (_, 4060) when Is("KP") => new RectI(52, 28, 6032, 4032),
            (_, 4950) when IsLike("K-1") => new RectI(4, 18, 7380, 4932),
            (_, 5552) when Is("645D") => new RectI(48, 29, 7328, 5502),

            // Not dcraw's: measured on files of both cameras. The K-70's own DNG files leave two more columns out.
            (6080, 4064) when Is("K-70") || Is("KF") => new RectI(56, 28, 6024, 4024),

            // Not dcraw's: LibRaw's areas, the second one from Adobe's DNG files. A K-1 stores a smaller picture in its APS-C mode.
            _ when IsLike("K-1") && height > 18 => new RectI(0, 18, width, height - 18),
            (6304, 4224) when IsLike("K-3 Mark III") => new RectI(26, 34, 6224, 4160),
            _ => null,
        };
        bool isBggr =
            (width, height) == (4864, 3136) || (area is not null && (Is("K-r") || Is("K-x") || Is("K-7") || height == 3284));
        RawMosaic mosaic =
            isBggr ? BayerPlaces.Bggr
            : height == 5552 && Is("645D") ? BayerPlaces.Grbg
            : BayerPlaces.Rggb;
        return (area ?? new RectI(0, 0, width, height), mosaic);

        bool Is(string name) => model.Equals(name, StringComparison.OrdinalIgnoreCase);
        bool IsLike(string name) => model.StartsWith(name, StringComparison.OrdinalIgnoreCase);
    }
}
