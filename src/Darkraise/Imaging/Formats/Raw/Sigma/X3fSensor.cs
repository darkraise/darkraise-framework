// Origin: https://github.com/Kalpanika/x3f (src/x3f_image.c, src/x3f_process.c, src/x3f_meta.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>The lit part, the white level and the shielded borders of a Foveon sensor, by the camera's settings.</summary>
internal static class X3fSensor
{
    // The sd Quattro H, whose settings place the shielded rows at the bottom inside the picture.
    private const uint QuattroH = 41;

    /// <summary>The lit part of a picture of this size, or the whole one when the settings do not say.</summary>
    /// <exception cref="MalformedFileException">The settings are damaged.</exception>
    public static RectI ActiveArea(X3fCamf camf, int width, int height) =>
        AreaOf(camf, "ActiveImageArea", width, height) ?? new RectI(0, 0, width, height);

    /// <summary>The highest sample of each channel.</summary>
    /// <exception cref="MalformedFileException">The settings do not state it.</exception>
    public static double[] White(X3fCamf camf)
    {
        if (camf.Unsigned("ImageDepth") is { } bits)
        {
            if (bits is < 1 or > 16)
                throw new MalformedFileException($"The X3F file states samples of {bits} bits.");
            double most = (1 << (int)bits) - 1;
            return [most, most, most];
        }

        bool isTrue = IsStated(camf, "WhiteBalanceColorCorrections") && IsStated(camf, "WhiteBalanceGains");
        double[] white = camf.Numbers(isTrue ? "RawSaturationLevel" : "SaturationLevel", X3fNumber.Signed, 3);
        return white.Length == 0 ? throw new MalformedFileException("The X3F file states no white level.") : white;
    }

    /// <summary>The mean of the samples that the shield covers, for each channel.</summary>
    /// <param name="camf">The settings.</param>
    /// <param name="model">The model.</param>
    /// <param name="frame">The whole picture.</param>
    /// <param name="isQuattro">Whether a sample of the first two channels fills two columns and rows of the frame.</param>
    /// <param name="cancellationToken">Checked at each row.</param>
    /// <exception cref="MalformedFileException">The settings name no such part.</exception>
    public static double[] Black(X3fCamf camf, string model, RawFrame frame, bool isQuattro, CancellationToken cancellationToken)
    {
        double[] black = new double[3];
        for (int channel = 0; channel < black.Length; channel++)
        {
            int step = isQuattro && channel < 2 ? 2 : 1;
            long sum = 0;
            long count = 0;
            foreach (RectI area in ShieldedAreas(camf, model, frame.Width / step, frame.Height / step))
            {
                for (int y = area.Y; y < area.Bottom; y++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ReadOnlySpan<ushort> row = frame.Row(y * step);
                    for (int x = area.X; x < area.Right; x++)
                        sum += row[x * step * 3 + channel];
                }

                count += (long)area.Width * area.Height;
            }

            if (count == 0)
                throw new MalformedFileException("The X3F file names no shielded part of its sensor, so its black is not known.");
            black[channel] = (double)sum / count;
        }

        return black;
    }

    private static List<RectI> ShieldedAreas(X3fCamf camf, string model, int width, int height)
    {
        var areas = new List<RectI>(4);
        if (AreaOf(camf, "DarkShieldTop", width, height) is { } top)
            areas.Add(top);
        // The DP2's settings name wrong rows at the bottom, too.
        bool isBottomWrong = model == "DP2" || camf.Unsigned("CAMERAID") == QuattroH;
        if (!isBottomWrong && AreaOf(camf, "DarkShieldBottom", width, height) is { } bottom)
            areas.Add(bottom);
        double[] columns = camf.Numbers("DarkShieldColRange", X3fNumber.Unsigned, 2, 2);
        for (int side = 0; side < columns.Length; side += 2)
        {
            if (InPicture(camf, [columns[side], 0, columns[side + 1], uint.MaxValue], width, height) is { } area)
                areas.Add(area);
        }

        return areas;
    }

    private static RectI? AreaOf(X3fCamf camf, string name, int width, int height) =>
        camf.Numbers(name, X3fNumber.Unsigned, 4) is { Length: not 0 } corners ? InPicture(camf, corners, width, height) : null;

    // The settings count the columns and rows of the whole sensor, of which the picture holds the part named KeepImageArea, in
    // its own resolution. Both corners belong to a part. Null when the two do not meet or a part is empty.
    private static RectI? InPicture(X3fCamf camf, double[] corners, int width, int height)
    {
        if (camf.Numbers("KeepImageArea", X3fNumber.Unsigned, 4) is not { Length: not 0 } keep)
            return null;

        (int left, int right) = Scaled(corners[0], corners[2], keep[0], keep[2], width);
        (int top, int bottom) = Scaled(corners[1], corners[3], keep[1], keep[3], height);
        return left > right || top > bottom ? null : new RectI(left, top, right - left + 1, bottom - top + 1);
    }

    private static (int First, int Last) Scaled(double first, double last, double keepFirst, double keepLast, int size)
    {
        if (first > last || first > keepLast || last < keepFirst || keepFirst > keepLast)
            return (1, 0);

        double kept = keepLast - keepFirst + 1;
        return (
            (int)Math.Floor((Math.Max(first, keepFirst) - keepFirst) * size / kept),
            (int)Math.Floor((Math.Min(last, keepLast) - keepFirst) * size / kept)
        );
    }

    private static bool IsStated(X3fCamf camf, string list) => camf.HasList(list) || camf.HasList("DP1_" + list);
}
