using Darkraise.Tests.Fonts;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Shaping;

// Synthetic fonts for line layout and fallback: 1,000 units an em, ascender 800 and descender -200, each range of
// characters mapped to consecutive glyphs from 1, every glyph of a range as wide as the range says (.notdef 500).
internal static class LineFonts
{
    public static ShapingFont Create(params (int First, int Last, int Advance)[] ranges) => Create(ranges, null, []);

    public static ShapingFont Create(
        (int First, int Last, int Advance)[] ranges,
        ShapingLimits? limits,
        params (string Tag, byte[] Data)[] tables
    )
    {
        var groups = new List<(long, long, long)>();
        var metrics = new List<int> { 500, 0 };
        int glyph = 1;
        foreach ((int first, int last, int advance) in ranges)
        {
            groups.Add((first, last, glyph));
            for (int c = first; c <= last; c++)
            {
                metrics.AddRange([advance, 0]);
            }

            glyph += last - first + 1;
        }

        SfntBuilder builder = new SfntBuilder()
            .Glyphs([.. Enumerable.Repeat(Array.Empty<byte>(), glyph)])
            .Set("hmtx", Words([.. metrics]))
            .Set("cmap", Cmap((3, 10, Groups(12, [.. groups]))));
        foreach ((string tag, byte[] data) in tables)
        {
            builder.Set(tag, data);
        }

        return ShapingFont.Create(FontFile.Load(builder.Build()).Faces[0].DefaultInstance, limits);
    }

    // OpenType kern version 0 with one format 0 subtable of the pairs, by glyph.
    public static byte[] Kern(params (int Left, int Right, int Value)[] pairs) =>
        [
            .. Words(0, 1),
            .. Words(0, 14 + (6 * pairs.Length), 0x0001),
            .. Words(pairs.Length, 0, 0, 0),
            .. pairs.OrderBy(pair => (pair.Left << 16) | pair.Right).SelectMany(pair => Words(pair.Left, pair.Right, pair.Value)),
        ];
}
