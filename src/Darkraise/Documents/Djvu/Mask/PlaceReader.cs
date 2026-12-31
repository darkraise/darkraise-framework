// Ported from djvu-rs 0.43.0 (crate djvu-jb2), MIT License, Copyright (c) 2026 Lev Matyushkin.

using Darkraise.Documents.Djvu.Coding;

namespace Darkraise.Documents.Djvu.Mask;

/// <summary>
/// Reads where the shapes of a page stand: each after the one before in its line, or first in a new line. Heights are
/// counted from the bottom of the page.
/// </summary>
internal sealed class PlaceReader(int pageHeight)
{
    private readonly long[] _last = [0, 0, 0];
    private byte _isNewLine;
    private int _next;
    private long _lineLeft = -1;
    private long _lineBottom = pageHeight - 1;
    private long _end;

    /// <summary>Gives the left and the lower side of the next shape.</summary>
    internal (long Left, long Bottom) Read(ref ZpDecoder decoder, MaskNumbers numbers, Shape shape)
    {
        long left,
            bottom;
        if (decoder.Read(ref _isNewLine))
        {
            left = _lineLeft += numbers.LineRight.Read(ref decoder, ZpNumber.Least, ZpNumber.Most);
            bottom = _lineBottom += numbers.LineUp.Read(ref decoder, ZpNumber.Least, ZpNumber.Most) - shape.Height + 1;
            Array.Fill(_last, bottom);
        }
        else
        {
            left = _end + numbers.Right.Read(ref decoder, ZpNumber.Least, ZpNumber.Most);
            // The middle one of the last three stands on the line, where one may be a comma.
            long middle = Math.Max(Math.Min(_last[0], _last[1]), Math.Min(Math.Max(_last[0], _last[1]), _last[2]));
            bottom = middle + numbers.Up.Read(ref decoder, ZpNumber.Least, ZpNumber.Most);
        }

        _last[_next] = bottom;
        _next = (_next + 1) % 3;
        _end = left + shape.Width - 1;
        return (left, bottom);
    }
}
