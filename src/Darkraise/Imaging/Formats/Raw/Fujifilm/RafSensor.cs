// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Fujifilm;

/// <summary>Where a RAF's lit samples lie, and their colours.</summary>
/// <param name="Area">The lit part of the frame, inside it and not empty.</param>
/// <param name="Crop">The camera's default crop from <paramref name="Area"/>'s corner, inside it and not empty.</param>
/// <param name="Mosaic">The colours from <paramref name="Area"/>'s corner.</param>
/// <param name="Grid">How a SuperCCD's samples stand; null for a sensor with upright lines.</param>
internal sealed record RafSensor(RectI Area, RectI Crop, RawMosaic Mosaic, SuperCcdGrid? Grid)
{
    /// <exception cref="MalformedFileException">The frame has no place for a lit part.</exception>
    public static RafSensor Read(RafDirectory directory, string model, SizeI frame)
    {
        (SizeI lit, RectI crop) = Upright(directory, model, frame);
        RectI area = RectI.Intersect(AreaOf(directory, model, frame, lit, crop), new RectI(0, 0, frame.Width, frame.Height));
        if (area.IsEmpty)
            throw new MalformedFileException($"The RAF's {frame.Width}x{frame.Height} samples have no lit part.");

        crop = RectI.Intersect(crop with { X = crop.X - area.X, Y = crop.Y - area.Y }, new RectI(0, 0, area.Width, area.Height));
        if (crop.IsEmpty)
            crop = new RectI(0, 0, area.Width, area.Height);
        if (!directory.IsSuperCcd)
            return new RafSensor(area, crop, MosaicOf(directory, model, area, lit.Width), null);

        var grid = SuperCcdGrid.Create(new SizeI(area.Width, area.Height), directory.HasShiftedRows);
        return new RafSensor(area with { Width = grid.Stored.Width }, crop, grid.StoredMosaic, grid);
    }

    // The directory's numbers in the frame's columns and rows.
    private static (SizeI Lit, RectI Crop) Upright(RafDirectory directory, string model, SizeI frame)
    {
        RectI crop = directory.Crop;
        // This camera's sensor lies on its side, and so do its numbers.
        if (model == RafFile.S2Pro)
            return (new SizeI(2880, 2144), new RectI(crop.Y * 2, crop.X / 2, crop.Height * 2, crop.Width / 2));

        int width = directory.Lit.Width == 0 ? frame.Width : directory.Lit.Width;
        int height = directory.Lit.Height == 0 ? frame.Height : directory.Lit.Height;
        if (!directory.HasShiftedRows)
            return (new SizeI(width, height), crop);
        return (
            new SizeI(directory.Lit.Width == 0 ? width : width / 2, directory.Lit.Height == 0 ? height : height * 2),
            new RectI(crop.X / 2, crop.Y * 2, crop.Width / 2, crop.Height * 2)
        );
    }

    private static RectI AreaOf(RafDirectory directory, string model, SizeI frame, SizeI lit, RectI crop)
    {
        SizeI stored = directory.Stored.Width == 0 || directory.Stored.Height == 0 ? frame : directory.Stored;

        // Sensors whose files state another lit part than the one LibRaw takes, which leaves out unlit columns and rows.
        RectI? known = (stored.Width, stored.Height) switch
        {
            (4992, 3296) => new RectI(6, 0, 4934, 3296),
            (6336, 4182) => new RectI(0, 6, 6252, 4176),
            (6384, 4182) => new RectI(0, 6, 6246, 4170),
            (7872, 5196) => new RectI(0, 6, 7752, 5178),
            (8472, 6210) => new RectI(0, 0, 8280, 6208),
            (11808, 8754) => new RectI(0, 2, 11662, 8746),
            _ => model == "S3Pro" && !crop.IsEmpty ? crop : null,
        };
        if (known is { } area)
            return area;

        int width = lit.Width;
        int left = Margin(stored.Width, width);
        int top = Margin(stored.Height, lit.Height);
        if (width is 4032 or 4952 or 6032 or 8280)
            left = 0;
        if (width == 3328)
            (left, width) = (34, 3262);
        if (width == 4936)
            left = 4;
        if (IsOutsize(model))
            (left, width) = (0, width + 2);
        return new RectI(left, top, width, lit.Height);
    }

    private static int Margin(int stored, int lit) => stored <= lit ? 0 : (stored - lit) / 4 * 2;

    private static bool IsOutsize(string model) => model is "HS50EXR" or "F900EXR";

    private static RawMosaic MosaicOf(RafDirectory directory, string model, RectI area, int litWidth)
    {
        if (directory.XTrans is not { } colors)
        {
            bool isBlueFirst = litWidth is 2848 or 3664 || IsOutsize(model);
            return new RawMosaic(2, 2, isBlueFirst ? [2, 1, 1, 0] : [0, 1, 1, 2]);
        }

        const int Side = 6;
        byte[] shifted = new byte[Side * Side];
        for (int i = 0; i < shifted.Length; i++)
            shifted[i] = colors[(i / Side + area.Y) % Side * Side + (i + area.X) % Side];
        return new RawMosaic(Side, Side, shifted);
    }
}
