using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

// Writes entries of the glyf table by hand.
internal static class GlyphBuilder
{
    public const int Words16 = 0x0001;
    public const int Offsets = 0x0002;
    public const int Scale = 0x0008;
    public const int XAndYScale = 0x0040;
    public const int TwoByTwo = 0x0080;
    public const int Instructions = 0x0100;
    public const int MyMetrics = 0x0200;
    public const int ScaledOffset = 0x0800;
    public const int UnscaledOffset = 0x1000;

    // Contours with one flag byte and two long deltas per point.
    public static byte[] Simple(int[] ends, params (int X, int Y, bool OnCurve)[] points) =>
        [
            .. Words([
                ends.Length,
                points.Min(point => point.X),
                points.Min(point => point.Y),
                points.Max(point => point.X),
                points.Max(point => point.Y),
                .. ends,
                0,
            ]),
            .. points.Select(point => (byte)(point.OnCurve ? 1 : 0)),
            .. Words([.. points.Select((point, i) => point.X - (i == 0 ? 0 : points[i - 1].X))]),
            .. Words([.. points.Select((point, i) => point.Y - (i == 0 ? 0 : points[i - 1].Y))]),
        ];

    // One contour of `count` points at the origin, which flags alone describe.
    public static byte[] Repeated(int count)
    {
        var glyph = new List<byte>(Words(1, 0, 0, 0, 0, count - 1, 0));
        for (int left = count; left > 0; left -= 256)
            glyph.AddRange([0x39, (byte)(Math.Min(left, 256) - 1)]);
        return [.. glyph];
    }

    public static byte[] Composite(int left, params byte[][] parts)
    {
        var glyph = new List<byte>(Words(-1, left, 0, 0, 0));
        for (int i = 0; i < parts.Length; i++)
        {
            byte[] part = [.. parts[i]];
            if (i < parts.Length - 1)
                part[1] |= 0x20;
            glyph.AddRange(part);
        }

        return [.. glyph];
    }

    public static byte[] Part(int flags, int glyph, int first, int second, params int[] transform) =>
        [
            .. Words(flags, glyph),
            .. (flags & Words16) != 0 ? Words(first, second) : [(byte)first, (byte)second],
            .. Words(transform),
        ];
}
