// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Samsung;

/// <summary>The lit part of a Samsung sensor, the arrangement of its colours and the camera's crop.</summary>
internal static class SamsungSensor
{
    private const string Ex1 = "EX1";
    private const string Ex2F = "EX2F";
    private const string Wb2000 = "WB2000";

    /// <summary>The width of the sensors with covered columns at both sides.</summary>
    public const int CoveredWidth = 4704;

    /// <summary>Whether the uncompressed words are little-endian whatever the byte order of the file is.</summary>
    public static bool HasLittleEndianWords(string model) => model is Ex1 or Wb2000;

    /// <summary>The active area in frame coordinates, and the mosaic at its corner.</summary>
    public static (RectI ActiveArea, RawMosaic Mosaic) Find(VendorTiff tiff, TiffIfd raw, int width, int height, int bits)
    {
        const ushort Pattern = 33422;
        ulong[] colors = tiff.Values(raw, Pattern);
        RawMosaic stated = colors is [<= 2, <= 2, <= 2, <= 2]
            ? BayerPlaces.Find(Array.ConvertAll(colors, color => (byte)color)) ?? BayerPlaces.Rggb
            : BayerPlaces.Rggb;
        return (width, height) switch
        {
            (CoveredWidth, _) => (new RectI(8, 8, width - 16, height - 8), stated),
            (5600, 3714) => (new RectI(64, 18, 5536, 3696), BayerPlaces.Grbg),
            (_, 3714) => (new RectI(0, 0, 5536, 3696), BayerPlaces.Grbg),
            (5632, _) => (new RectI(32 + bits, 2, 5542 - bits, 3694), stated),

            // From the first even row on; dcraw starts at row 17 with green and blue.
            (5664, _) => (new RectI(96, 18, 5544, height - 18), BayerPlaces.Rggb),
            (6496, _) => (new RectI(0, 0, width, height), BayerPlaces.Grbg),
            _ when tiff.Model == Ex1 => (Compact(3682, 6, 20, 46, 10), stated),
            _ when tiff.Model == Wb2000 => (Compact(3718, 10, 3, 56, 28), stated),

            // Likewise; dcraw's part holds 24 covered columns at the left and 13 rows above the picture.
            _ when tiff.Model == Ex2F => (
                LaterFacts.LitPart(tiff.Make, tiff.Model, width, height) ?? new RectI(0, 4, 4070, 3044),
                BayerPlaces.Rggb
            ),
            _ => (new RectI(0, 0, width, height), stated),
        };

        // A frame with more lit columns than `most` has more covered ones, and covered rows above them.
        RectI Compact(int most, int columns, int rows, int moreColumns, int moreRows) =>
            width - columns > most
                ? new RectI(0, 8, width - columns - moreColumns, height - rows - moreRows)
                : new RectI(0, 2, width - columns, height - rows);
    }

    /// <summary>
    /// The camera's crop in frame coordinates, or null. Some files state one that is not as large as the picture their own Exif
    /// directory describes; it does not count.
    /// </summary>
    public static RectI? Crop(VendorTiff tiff, MakerNote? note)
    {
        const ushort Sizes = 0xA010;
        const ushort ExifWidth = 40962;
        const ushort ExifHeight = 40963;
        if (note?.Integers(Sizes) is not [_, _, _, _, var left, var top, var right, var bottom])
            return null;

        foreach (TiffIfd directory in tiff.Directories)
        {
            (long width, long height) = (tiff.Value(directory, ExifWidth), tiff.Value(directory, ExifHeight));
            if (width is > 0 and <= ushort.MaxValue && (width, height) == (right - left, bottom - top))
                return new RectI((int)left, (int)top, (int)width, (int)height);
        }

        return null;
    }
}
