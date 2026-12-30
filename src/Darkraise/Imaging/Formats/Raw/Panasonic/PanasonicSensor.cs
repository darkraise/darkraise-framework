// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Panasonic;

/// <summary>The lit part of a Panasonic sensor, the camera's crop and the arrangement of the colours.</summary>
internal static class PanasonicSensor
{
    // Sensors whose borders differ from what the file's crop lets expect: the stored size, the left and top margins, and what
    // the lit width and height gain.
    private static readonly (int Width, int Height, int Left, int Top, int More, int Higher)[] s_margins =
    [
        (3130, 1743, 4, 0, -6, 0),
        (3130, 2055, 4, 0, -6, 0),
        (3130, 2319, 4, 0, -6, 0),
        (3170, 2103, 18, 0, -42, 20),
        (3170, 2367, 18, 13, -42, -21),
        (3177, 2367, 0, 0, -1, 0),
        (3304, 2458, 0, 0, -1, 0),
        (3330, 2463, 9, 0, -5, 0),
        (3330, 2479, 9, 0, -17, 4),
        (3370, 1899, 15, 0, -44, 20),
        (3370, 2235, 15, 0, -44, 20),
        (3370, 2511, 15, 10, -44, -21),
        (3690, 2751, 3, 0, -8, -3),
        (3710, 2751, 0, 0, -3, 0),
        (3724, 2450, 0, 0, 0, -2),
        (3770, 2487, 17, 0, -44, 19),
        (3770, 2799, 17, 15, -44, -19),
        (3880, 2170, 6, 0, -6, 0),
        (4060, 3018, 0, 0, 0, -2),
        (4290, 2391, 3, 0, -8, -1),
        (4330, 2439, 17, 15, -44, -19),
        (4508, 2962, 0, 0, -3, -4),
        (4508, 3330, 0, 0, -3, -6),
    ];

    /// <summary>The active area and the crop, in frame coordinates; the crop is null when the file states none.</summary>
    /// <remarks>
    /// The file states the crop alone. The lit part has its margins on both sides and 12 rows below it, as far as there are.
    /// </remarks>
    public static (RectI ActiveArea, RectI? Crop) Find(VendorTiff tiff, TiffIfd raw, int width, int height)
    {
        const int RowsBelow = 12;
        RectI? sensor = Borders(tiff, raw, 4);
        (int left, int top, int across, int down) = sensor is { } inner
            ? (0, 0, inner.X + inner.Right, Math.Min(inner.Bottom + RowsBelow, height))
            : (0, 0, width, height);
        foreach ((int storedWidth, int storedHeight, int l, int t, int more, int higher) in s_margins)
        {
            if ((storedWidth, storedHeight) == (width, height))
                (left, top, across, down) = (l, t, across + more, down + higher);
        }

        // The second borders are those of the picture's shape chosen in the camera.
        return (new RectI(left, top, across, down), Borders(tiff, raw, 0x2F) ?? sensor);
    }

    /// <summary>The colours at the corner of <paramref name="area"/>.</summary>
    /// <param name="pattern">What the file states: 1-4, or 0.</param>
    /// <param name="area">The active area in frame coordinates.</param>
    public static RawMosaic Mosaic(int pattern, RectI area)
    {
        ReadOnlySpan<RawMosaic> mosaics = [BayerPlaces.Rggb, BayerPlaces.Grbg, BayerPlaces.Gbrg, BayerPlaces.Bggr];
        int first = pattern is >= 1 and <= 4 ? pattern - 1 : 0;
        return mosaics[(first ^ (area.X & 1) ^ (area.Y << 1)) & 3];
    }

    // Four numbers from a tag on: the first row and column, and the row and column past the last.
    private static RectI? Borders(VendorTiff tiff, TiffIfd raw, ushort tag)
    {
        int top = Number(0);
        int left = Number(1);
        int bottom = Number(2);
        int right = Number(3);
        return right > left && bottom > top ? new RectI(left, top, right - left, bottom - top) : null;

        int Number(int index) => (int)Math.Min(tiff.Value(raw, (ushort)(tag + index)), ushort.MaxValue);
    }
}
