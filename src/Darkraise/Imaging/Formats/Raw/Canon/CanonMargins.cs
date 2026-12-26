// Origin: https://dechifro.org/dcraw/dcraw.c (canon[], identify, crop_masked_pixels)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>The lit part of a sensor, its covered columns beside it and the first two rows of its colour pattern.</summary>
/// <param name="ActiveArea">The lit part. Its corner has even coordinates.</param>
/// <param name="Covered">The columns that black is measured on; empty when the file states black itself.</param>
/// <param name="Mosaic">The colours from the lit part's corner.</param>
internal sealed record CanonMargins(RectI ActiveArea, RectI[] Covered, RawMosaic Mosaic)
{
    // The pattern of nearly every sensor from its lit part's corner, and those of the others.
    private static readonly byte[] s_rggb = [0, 1, 1, 2];
    private static readonly byte[] s_grbg = [1, 0, 2, 1];
    private static readonly byte[] s_gbrg = [1, 2, 0, 1];
    private static readonly byte[] s_bggr = [2, 1, 1, 0];

    // Eleven numbers a sensor: its size, the columns and rows to leave out at the left, top, right and bottom, four numbers
    // of the covered columns, and 1 for a pattern that starts with green and blue. Of the four, the second is what the left
    // columns lose beside the picture, the last what the right ones lose at the sensor's edge, and the third what both lose
    // at their left: dcraw overwrites the first with it before it measures. The two last rows are not dcraw's: the PowerShot SX70 HS and the EOS R5 Mark II cropped to APS-C.
    private static readonly ushort[][] s_sensors =
    [
        [1944, 1416, 0, 0, 48, 0, 0, 0, 0, 0, 0],
        [2144, 1560, 4, 8, 52, 2, 0, 0, 0, 25, 0],
        [2224, 1456, 48, 6, 0, 2, 0, 0, 0, 0, 0],
        [2376, 1728, 12, 6, 52, 2, 0, 0, 0, 0, 0],
        [2672, 1968, 12, 6, 44, 2, 0, 0, 0, 0, 0],
        [3152, 2068, 64, 12, 0, 0, 16, 0, 0, 0, 0],
        [3160, 2344, 44, 12, 4, 4, 0, 0, 0, 0, 0],
        [3344, 2484, 4, 6, 52, 6, 0, 0, 0, 0, 0],
        [3516, 2328, 42, 14, 0, 0, 0, 0, 0, 0, 0],
        [3596, 2360, 74, 12, 0, 0, 0, 0, 0, 0, 0],
        [3744, 2784, 52, 12, 8, 12, 0, 0, 0, 0, 0],
        [3944, 2622, 30, 18, 6, 2, 0, 0, 0, 0, 0],
        [3948, 2622, 42, 18, 0, 2, 0, 0, 0, 0, 0],
        [3984, 2622, 76, 20, 0, 2, 14, 0, 0, 0, 0],
        [4104, 3048, 48, 12, 24, 12, 0, 0, 0, 0, 0],
        [4116, 2178, 4, 2, 0, 0, 0, 0, 0, 0, 0],
        [4152, 2772, 192, 12, 0, 0, 0, 0, 0, 0, 0],
        [4160, 3124, 104, 11, 8, 65, 0, 0, 0, 0, 0],
        [4176, 3062, 96, 17, 8, 0, 0, 16, 0, 7, 1],
        [4192, 3062, 96, 17, 24, 0, 0, 16, 0, 0, 1],
        [4312, 2876, 22, 18, 0, 2, 0, 0, 0, 0, 0],
        [4352, 2874, 62, 18, 0, 0, 0, 0, 0, 0, 0],
        [4476, 2954, 90, 34, 0, 0, 0, 0, 0, 0, 0],
        [4480, 3348, 12, 10, 36, 12, 0, 0, 0, 18, 1],
        [4480, 3366, 80, 50, 0, 0, 0, 0, 0, 0, 0],
        [4496, 3366, 80, 50, 12, 0, 0, 0, 0, 0, 0],
        [4768, 3516, 96, 16, 0, 0, 0, 16, 0, 0, 0],
        [4832, 3204, 62, 26, 0, 0, 0, 0, 0, 0, 0],
        [4832, 3228, 62, 51, 0, 0, 0, 0, 0, 0, 0],
        [5108, 3349, 98, 13, 0, 0, 0, 0, 0, 0, 0],
        [5120, 3318, 142, 45, 62, 0, 0, 0, 0, 0, 0],
        [5280, 3528, 72, 52, 0, 0, 0, 0, 0, 0, 0],
        [5344, 3516, 142, 51, 0, 0, 0, 0, 0, 0, 0],
        [5344, 3584, 126, 100, 0, 2, 0, 0, 0, 0, 0],
        [5360, 3516, 158, 51, 0, 0, 0, 0, 0, 0, 0],
        [5568, 3708, 72, 38, 0, 0, 0, 0, 0, 0, 0],
        [5632, 3710, 96, 17, 0, 0, 0, 16, 0, 0, 1],
        [5712, 3774, 62, 20, 10, 2, 0, 0, 0, 0, 0],
        [5792, 3804, 158, 51, 0, 0, 0, 0, 0, 0, 0],
        [5920, 3950, 122, 80, 2, 0, 0, 0, 0, 0, 0],
        [6096, 4051, 76, 35, 0, 0, 0, 0, 0, 0, 0],
        [6096, 4056, 72, 34, 0, 0, 0, 0, 0, 0, 0],
        [6288, 4056, 264, 36, 0, 0, 0, 0, 0, 0, 0],
        [6384, 4224, 120, 44, 0, 0, 0, 0, 0, 0, 0],
        [6880, 4544, 136, 42, 0, 0, 0, 0, 0, 0, 0],
        [8896, 5920, 160, 64, 0, 0, 0, 0, 0, 0, 0],
        [5344, 3950, 98, 18, 0, 0, 0, 24, 0, 0, 0],
        [5376, 3574, 258, 162, 0, 0, 128, 2, 128, 0, 0],
    ];

    /// <summary>The margins of a stored picture: those of the sensors listed here by its size, else what the file states.</summary>
    /// <param name="width">The width of the stored picture.</param>
    /// <param name="height">The height of the stored picture.</param>
    /// <param name="layout">The pattern: 0 to 3 for a corner of red, green and red, green and blue, blue.</param>
    /// <param name="camera">The camera, whose sensor's description counts when it is of this size.</param>
    public static CanonMargins Of(int width, int height, int layout, CanonCamera camera)
    {
        byte[] colors = layout switch
        {
            1 => s_grbg,
            2 => s_gbrg,
            3 => s_bggr,
            _ => s_rggb,
        };
        var whole = new RectI(0, 0, width, height);
        if (Array.Find(s_sensors, row => row[0] == width && row[1] == height) is not { } sensor)
            return Even(Stated(whole, camera), [], colors);

        (int left, int top) = (sensor[2], sensor[3]);
        (int litWidth, int litHeight) = (width - left - sensor[4], height - top - sensor[5]);

        // The PowerShots G11 and S90 have the size of the G10.
        const uint PowerShotG11 = 0x272_0000;
        if ((camera.Id | 0x2_0000) == PowerShotG11)
            (left, top) = (8, 16);
        if (camera.Id == CanonModels.Eos80D)
            (top, litHeight) = (top - 2, litHeight + 2);

        const int Edge = 2;
        RectI[] covered =
        [
            Columns(sensor[8] + Edge, left - sensor[7] - Edge),
            Columns(left + litWidth + sensor[8] + Edge, width - sensor[9]),
        ];
        RectI lit = RectI.Intersect(new RectI(left, top, litWidth, litHeight), whole);
        return Even(lit, covered, sensor[10] == 1 ? s_gbrg : colors);

        RectI Columns(int from, int to) => new(from, top, Math.Max(to - from, 0), litHeight);
    }

    // The reference leaves out the last column and row, though the file counts them to the picture and its crop.
    private static RectI Stated(RectI whole, CanonCamera camera)
    {
        if (camera.Sensor is not { } sensor || (sensor.Width, sensor.Height) != (whole.Width, whole.Height))
            return whole;

        RectI picture = sensor.Picture;
        int left = picture.X + 1 & ~1;
        int top = picture.Y + 1 & ~1;
        RectI lit = RectI.Intersect(new RectI(left, top, picture.Right - left, picture.Bottom - top), whole);
        return lit.IsEmpty ? whole : lit;
    }

    // A corner of odd coordinates moves in to the next even ones, and the pattern with it.
    private static CanonMargins Even(RectI area, RectI[] covered, byte[] colors)
    {
        int right = area.X & 1;
        int down = area.Y & 1;
        var mosaic = new RawMosaic(2, 2, colors);
        if ((right | down) == 0)
            return new CanonMargins(area, covered, mosaic);

        byte[] moved =
        [
            .. Enumerable.Range(0, colors.Length).Select(i => (byte)mosaic.ColorAt((i & 1) + right, (i >> 1) + down)),
        ];
        return new CanonMargins(
            new RectI(area.X + right, area.Y + down, area.Width - right, area.Height - down),
            Array.ConvertAll(covered, part => new RectI(part.X, part.Y + down, part.Width, Math.Max(part.Height - down, 0))),
            new RawMosaic(2, 2, moved)
        );
    }
}
