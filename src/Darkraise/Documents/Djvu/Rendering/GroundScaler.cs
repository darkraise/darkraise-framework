// Ported from djvu-rs 0.43.0, MIT License, Copyright (c) 2026 Lev Matyushkin.

using Darkraise.Documents.Djvu.Wavelets;

namespace Darkraise.Documents.Djvu.Rendering;

/// <summary>
/// Gives the rows of a page's ground, which mostly has fewer pixels than the page: a row between two of its rows first, then
/// the pixels between two of its pixels, in sixteenths and rounded each time, so that pages look as they do elsewhere.
/// </summary>
internal sealed class GroundScaler
{
    private const int Parts = 16;

    private readonly ColourPlane _plane;
    private readonly int _pageHeight;
    private readonly int[] _columns;
    private readonly byte[] _row;
    private int _rowPlace = int.MinValue;

    internal GroundScaler(ColourPlane plane, int pageWidth, int pageHeight)
    {
        (_plane, _pageHeight) = (plane, pageHeight);
        Reduction = FindReduction(plane, pageWidth, pageHeight);
        _columns = new int[pageWidth];
        for (int x = 0; x < pageWidth; x++)
            _columns[x] = Place(x, pageWidth, plane.Width);
        // One pixel more, for what lies between the last one and nothing.
        _row = new byte[(plane.Width + 1) * 3];
    }

    /// <summary>How many pixels of the page a pixel of the ground covers; 0 when it is not a whole number.</summary>
    private int Reduction { get; }

    /// <summary>The number of a page's pixels for each of a plane, from 1 to 12; 0 when there is none that fits.</summary>
    internal static int FindReduction(ColourPlane plane, int pageWidth, int pageHeight)
    {
        for (int one = 1; one <= 12; one++)
        {
            if ((pageWidth + one - 1) / one == plane.Width && (pageHeight + one - 1) / one == plane.Height)
                return one;
        }

        return 0;
    }

    /// <summary>Writes a row of the page: red, green, blue and an alpha of 255 for each pixel.</summary>
    internal void Write(int y, Span<byte> row)
    {
        int place = Place(_pageHeight - 1 - y, _pageHeight, _plane.Height);
        if (place != _rowPlace)
        {
            _rowPlace = place;
            Mix(place);
        }

        ReadOnlySpan<byte> from = _row;
        for (int x = 0; x < _columns.Length; x++)
        {
            int column = _columns[x],
                part = column & (Parts - 1);
            ReadOnlySpan<byte> near = from.Slice((column >> 4) * 3, 6);
            Span<byte> to = row.Slice(x * 4, 4);
            to[3] = 255;
            to[2] = Lerp(near[2], near[5], part);
            to[1] = Lerp(near[1], near[4], part);
            to[0] = Lerp(near[0], near[3], part);
        }
    }

    // Rows of the page are counted from the bottom.
    private void Mix(int place)
    {
        int last = _plane.Height - 1,
            lower = place >> 4,
            part = place & (Parts - 1);
        ReadOnlySpan<byte> one = _plane.Row(last - lower),
            other = _plane.Row(last - Math.Min(lower + 1, last));
        for (int i = 0; i < one.Length; i++)
            _row[i] = Lerp(one[i], other[i], part);
        one = _row.AsSpan(_row.Length - 6, 3);
        one.CopyTo(_row.AsSpan(_row.Length - 3));
    }

    // The place of a pixel in the plane, in sixteenths.
    private int Place(int at, int pageLength, int planeLength)
    {
        int place =
            Reduction > 0
                ? ((Parts + Reduction) / (2 * Reduction)) - (Parts / 2) + (((Reduction / 2) + (at * Parts)) / Reduction)
                : (int)((((2L * at) + 1) * planeLength * Parts / (2L * pageLength)) - (Parts / 2));
        // Before the first pixel there is only itself.
        return Math.Clamp(place, 0, (planeLength - 1) * Parts);
    }

    private static byte Lerp(int one, int other, int part) =>
        (byte)(((one * (Parts - part)) + (other * part) + (Parts / 2)) >> 4);
}
