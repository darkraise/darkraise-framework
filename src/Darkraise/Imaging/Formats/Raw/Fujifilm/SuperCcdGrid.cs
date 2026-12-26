// Origin: https://dechifro.org/dcraw/dcraw.c (crop_masked_pixels, fuji_rotate)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Fujifilm;

/// <summary>
/// How the samples of a SuperCCD, whose lines run at 45 degrees, stand in the file and in the pictures made of them. The
/// stored samples go to a picture turned by 45 degrees, the diamond, in which they are a Bayer mosaic; the interpolated diamond
/// is turned back.
/// </summary>
internal sealed class SuperCcdGrid
{
    private static readonly double s_step = Math.Sqrt(0.5);

    private readonly bool _hasShiftedRows;

    // The diamond's row in which the first stored sample lies: the places along one line of the sensor less one.
    private readonly int _firstRow;

    private SuperCcdGrid(int places, int height, bool hasShiftedRows)
    {
        _hasShiftedRows = hasShiftedRows;
        _firstRow = places - 1;
        Stored = new SizeI(hasShiftedRows ? places : places * 2, height);
        int side = (hasShiftedRows ? height / 2 : height) + places;
        Diamond = new SizeI(side, side - 1);
        Turned = new SizeI((int)(_firstRow / s_step), (int)((side - 1 - _firstRow) / s_step));
        DiamondMosaic = new RawMosaic(2, 2, (places & 1) == 0 ? [1, 2, 0, 1] : [0, 1, 1, 2]);
        StoredMosaic = MosaicOfStored();
    }

    /// <summary>The lit stored samples.</summary>
    public SizeI Stored { get; }

    public SizeI Diamond { get; }

    /// <summary>The upright picture.</summary>
    public SizeI Turned { get; }

    public RawMosaic DiamondMosaic { get; }

    /// <summary>The colours of the stored samples, 2 columns by 4 rows or 4 by 2.</summary>
    public RawMosaic StoredMosaic { get; }

    /// <param name="lit">The lit stored samples; without shifted rows an odd last column is left out.</param>
    /// <param name="hasShiftedRows"><see cref="RafDirectory.HasShiftedRows"/>.</param>
    /// <exception cref="MalformedFileException">The sensor is too small or too narrow to be one.</exception>
    public static SuperCcdGrid Create(SizeI lit, bool hasShiftedRows)
    {
        const int Fewest = 4;
        if (lit.Width < Fewest || lit.Height < Fewest)
            throw new MalformedFileException($"The SuperCCD's lit part of {lit.Width}x{lit.Height} samples makes no picture.");

        var grid = new SuperCcdGrid(hasShiftedRows ? lit.Width : lit.Width / 2, lit.Height, hasShiftedRows);
        // The diamond around a long and narrow sensor is many times larger than its samples.
        const int LongestToShortest = 8;
        (int width, int height) = (grid.Turned.Width, grid.Turned.Height);
        if (Math.Max(width, height) > LongestToShortest * (long)Math.Min(width, height))
            throw new MalformedFileException($"No SuperCCD makes a picture of {width}x{height}.");
        return grid;
    }

    /// <summary>The part of the turned picture that a part of the stored samples covers.</summary>
    public RectI TurnedPart(RectI stored)
    {
        double across = _hasShiftedRows ? 1 / s_step : s_step;
        double down = _hasShiftedRows ? s_step : 1 / s_step;
        int left = (int)Math.Ceiling(stored.X * across);
        int top = (int)Math.Ceiling(stored.Y * down);
        int right = Math.Min((int)(stored.Right * across), Turned.Width);
        int bottom = Math.Min((int)(stored.Bottom * down), Turned.Height);
        return right > left && bottom > top
            ? new RectI(left, top, right - left, bottom - top)
            : new RectI(0, 0, Turned.Width, Turned.Height);
    }

    /// <summary>Copies one row of the diamond out of the stored samples; its corners are 0.</summary>
    public void FillDiamondRow(RawPicture stored, int y, Span<ushort> row)
    {
        for (int x = 0; x < row.Length; x++)
        {
            int column;
            int line;
            if (_hasShiftedRows)
            {
                line = x + y - _firstRow;
                column = x - (line + 1 >> 1);
            }
            else
            {
                column = x - y + _firstRow;
                line = x - (column + 1 >> 1);
            }

            bool isStored = (uint)column < (uint)Stored.Width && (uint)line < (uint)Stored.Height;
            row[x] = isStored ? stored.Row(line)[column] : (ushort)0;
        }
    }

    /// <summary>One row of the upright picture, bilinear between the diamond's pixels.</summary>
    public void FillTurnedRow(RawPicture diamond, int y, Span<ushort> row)
    {
        int channels = diamond.Channels;
        for (int x = 0; x < Turned.Width; x++)
        {
            Span<ushort> pixel = row.Slice(x * channels, channels);
            float atRow = (float)(_firstRow + (y - x) * s_step);
            float atColumn = (float)((y + x) * s_step);
            int top = (int)atRow;
            int left = (int)atColumn;
            if (top < 0 || top > Diamond.Height - 2 || left > Diamond.Width - 2)
            {
                pixel.Clear();
                continue;
            }

            float down = atRow - top;
            float across = atColumn - left;
            ReadOnlySpan<ushort> above = diamond.Row(top).Slice(left * channels, channels * 2);
            ReadOnlySpan<ushort> below = diamond.Row(top + 1).Slice(left * channels, channels * 2);
            for (int i = 0; i < pixel.Length; i++)
            {
                pixel[i] = (ushort)(
                    (above[i] * (1 - across) + above[i + channels] * across) * (1 - down)
                    + (below[i] * (1 - across) + below[i + channels] * across) * down
                );
            }
        }
    }

    /// <summary>The place of a stored sample in the diamond.</summary>
    public PointI ToDiamond(int column, int line) =>
        _hasShiftedRows
            ? new PointI(column + (line + 1 >> 1), _firstRow - column + (line >> 1))
            : new PointI(line + (column + 1 >> 1), _firstRow + line - (column >> 1));

    private RawMosaic MosaicOfStored()
    {
        (int columns, int rows) = _hasShiftedRows ? (2, 4) : (4, 2);
        byte[] colors = new byte[columns * rows];
        for (int i = 0; i < colors.Length; i++)
        {
            PointI place = ToDiamond(i % columns, i / columns);
            colors[i] = (byte)DiamondMosaic.ColorAt(place.X, place.Y);
        }

        return new RawMosaic(columns, rows, colors);
    }
}
