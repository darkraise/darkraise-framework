// Origin: https://dechifro.org/dcraw/dcraw.c (border_interpolate)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// Each missing colour is the mean of that colour's samples among a sample's neighbours: what every method does where it has
// no room for its own window. Where there is none, it is the mean of the nearest ones; dcraw leaves 0 there, in the corner of
// an X-Trans picture that starts in a block of four greens and throughout the patterns of large blocks it does not know.
internal static unsafe class BorderRule
{
    private const int MostRadius = 8;

    // Every sample of a row nearer than border to an edge of the picture; the others stay.
    public static void Row(BalancedMosaic source, int y, int border, ushort* rgb)
    {
        int width = source.Width;
        bool whole = y < border || y >= source.Height - border || width <= 2 * border;
        Range(source, y, 0, whole ? width : border, rgb);
        if (!whole)
            Range(source, y, width - border, width, rgb);
    }

    // The mean of the green samples around a sample of another colour.
    public static int Green(BalancedMosaic source, int y, int x) => Mean(source, y, x, 1);

    private static void Range(BalancedMosaic source, int y, int from, int to, ushort* rgb)
    {
        ReadOnlySpan<ushort> row = source.StoredRow(y);
        for (int x = from; x < to; x++)
        {
            int own = source.Pattern.ColorAt(x, y);
            for (int color = 0; color < 3; color++)
            {
                rgb[x * 3 + color] = (ushort)(color == own ? source.Sample(row, x, own) : Mean(source, y, x, color));
            }
        }
    }

    // 0 where the picture has no such colour within MostRadius; no side of a pattern is longer.
    public static int Mean(BalancedMosaic source, int y, int x, int color)
    {
        int sum = Sum(source, y, x, 1, color, out int count);
        for (int radius = 2; count == 0 && radius <= MostRadius; radius++)
            sum = Sum(source, y, x, radius, color, out count);
        return count == 0 ? 0 : sum / count;
    }

    private static int Sum(BalancedMosaic source, int y, int x, int radius, int color, out int count)
    {
        int sum = 0;
        count = 0;
        for (int row = Math.Max(0, y - radius); row <= Math.Min(source.Height - 1, y + radius); row++)
        {
            ReadOnlySpan<ushort> samples = source.StoredRow(row);
            for (int column = Math.Max(0, x - radius); column <= Math.Min(source.Width - 1, x + radius); column++)
            {
                if (source.Pattern.ColorAt(column, row) != color)
                    continue;

                sum += source.Sample(samples, column, color);
                count++;
            }
        }

        return sum;
    }
}
