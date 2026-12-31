// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttinterp.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.TrueType.Hinting;

// The points a program moves, in 64ths of a pixel: a glyph's, its four phantom points last, or the twilight zone's.
internal sealed class HintZone
{
    public const byte OnCurve = 0x01;
    public const byte TouchedX = 0x08;
    public const byte TouchedY = 0x10;
    public const byte Touched = TouchedX | TouchedY;

    // Where a point is now, where it was scaled to, and where it lies in font units.
    public int[] X = [];
    public int[] Y = [];
    public int[] ScaledX = [];
    public int[] ScaledY = [];
    public int[] UnitX = [];
    public int[] UnitY = [];
    public byte[] Tags = [];

    // The index of each contour's last point.
    public int[] ContourEnds = [];

    public int Count { get; set; }

    public int ContourCount { get; set; }

    public void Reserve(int points, int contours)
    {
        GlyphWork.Reserve(ref X, 0, points);
        GlyphWork.Reserve(ref Y, 0, points);
        GlyphWork.Reserve(ref ScaledX, 0, points);
        GlyphWork.Reserve(ref ScaledY, 0, points);
        GlyphWork.Reserve(ref UnitX, 0, points);
        GlyphWork.Reserve(ref UnitY, 0, points);
        GlyphWork.Reserve(ref Tags, 0, points);
        GlyphWork.Reserve(ref ContourEnds, 0, contours);
        Count = points;
        ContourCount = contours;
    }

    // Only what a program can change of the twilight zone, whose places in font units are all 0.
    public void CopyTwilight(HintZone from)
    {
        Reserve(from.Count, 0);
        int count = from.Count;
        from.X.AsSpan(0, count).CopyTo(X);
        from.Y.AsSpan(0, count).CopyTo(Y);
        from.ScaledX.AsSpan(0, count).CopyTo(ScaledX);
        from.ScaledY.AsSpan(0, count).CopyTo(ScaledY);
        from.Tags.AsSpan(0, count).CopyTo(Tags);
    }
}
