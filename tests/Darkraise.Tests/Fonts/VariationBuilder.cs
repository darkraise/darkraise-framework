using System.Text;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

// One variation of a glyph: where it applies, the points it names (packed; null for the shared ones) and its deltas.
public sealed record GlyphVariation(float[]? Peak, byte[]? Points, byte[] Deltas)
{
    public int SharedPeak { get; init; }

    public (float[] Start, float[] End)? Ends { get; init; }
}

// Writes the tables of variable fonts by hand.
internal static class VariationBuilder
{
    // The point list that stands for every point.
    public static byte[] AllPoints => [0];

    public static byte[] Fvar(params (string Tag, float Minimum, float Default, float Maximum)[] axes) => Fvar(axes, []);

    public static byte[] Fvar((string Tag, float Minimum, float Default, float Maximum)[] axes, params float[][] instances) =>
        [
            .. Words(1, 0, 16, 2, axes.Length, 20, instances.Length, 4 + (4 * axes.Length)),
            .. axes.SelectMany(
                (axis, i) =>
                    (byte[])
                        [
                            .. Encoding.Latin1.GetBytes(axis.Tag),
                            .. Fixed(axis.Minimum),
                            .. Fixed(axis.Default),
                            .. Fixed(axis.Maximum),
                            .. Words(0, 256 + i),
                        ]
            ),
            .. instances.SelectMany((values, i) => (byte[])[.. Words(300 + i, 0), .. values.SelectMany(Fixed)]),
        ];

    public static byte[] Avar(params (float From, float To)[][] maps) =>
        [
            .. Words(1, 0, 0, maps.Length),
            .. maps.SelectMany(map =>
                (byte[])[.. Words(map.Length), .. map.SelectMany(point => Fractions(point.From, point.To))]
            ),
        ];

    public static byte[] Gvar(int axes, float[][] sharedPeaks, params byte[][] glyphs) => Gvar(axes, sharedPeaks, false, glyphs);

    public static byte[] Gvar(int axes, float[][] sharedPeaks, bool isLong, params byte[][] glyphs)
    {
        var data = new List<byte>();
        var offsets = new List<int> { 0 };
        foreach (byte[] glyph in glyphs)
        {
            data.AddRange(glyph);
            data.AddRange(new byte[data.Count % 2]);
            offsets.Add(data.Count);
        }

        byte[] peaks = [.. sharedPeaks.SelectMany(Fractions)];
        byte[] written = isLong
            ? [.. offsets.SelectMany(offset => Long(offset))]
            : Words([.. offsets.Select(offset => offset / 2)]);
        int peaksStart = 20 + written.Length;
        return
        [
            .. Words(1, 0, axes, sharedPeaks.Length),
            .. Long(peaksStart),
            .. Words(glyphs.Length, isLong ? 1 : 0),
            .. Long(peaksStart + peaks.Length),
            .. written,
            .. peaks,
            .. data,
        ];
    }

    public static byte[] Variations(params GlyphVariation[] variations) => Variations(null, variations);

    public static byte[] Variations(byte[]? sharedPoints, params GlyphVariation[] variations)
    {
        var headers = new List<byte>();
        var bodies = new List<byte>(sharedPoints ?? []);
        foreach (GlyphVariation variation in variations)
        {
            byte[] body = [.. variation.Points ?? [], .. variation.Deltas];
            int flags =
                (variation.Peak is null ? variation.SharedPeak : 0x8000)
                | (variation.Ends is null ? 0 : 0x4000)
                | (variation.Points is null ? 0 : 0x2000);
            headers.AddRange([
                .. Words(body.Length, flags),
                .. Fractions(variation.Peak ?? []),
                .. Fractions(variation.Ends?.Start ?? []),
                .. Fractions(variation.Ends?.End ?? []),
            ]);
            bodies.AddRange(body);
        }

        return [.. Words(variations.Length | (sharedPoints is null ? 0 : 0x8000), 4 + headers.Count), .. headers, .. bodies];
    }

    // A point list in runs of one byte each; the numbers ascend.
    public static byte[] Points(params int[] points)
    {
        var packed = new List<byte>([(byte)points.Length]);
        int before = 0;
        foreach (int point in points)
        {
            packed.AddRange([0, (byte)(point - before)]);
            before = point;
        }

        return [.. packed];
    }

    // Deltas in runs of 16-bit numbers: every x, then every y.
    public static byte[] Deltas(params (int X, int Y)[] deltas) =>
        [.. Packed([.. deltas.Select(delta => delta.X)]), .. Packed([.. deltas.Select(delta => delta.Y)])];

    public static byte[] Store(
        (float Start, float Peak, float End)[][] regions,
        params (int[] Regions, int Wide, bool IsLong, int[][] Rows)[] lists
    )
    {
        int headerBytes = 8 + (4 * lists.Length);
        byte[] regionList =
        [
            .. Words(regions.Length == 0 ? 0 : regions[0].Length, regions.Length),
            .. regions.SelectMany(region => region.SelectMany(axis => Fractions(axis.Start, axis.Peak, axis.End))),
        ];
        var offsets = new List<byte>();
        var data = new List<byte>();
        foreach ((int[] used, int wide, bool isLong, int[][] rows) in lists)
        {
            offsets.AddRange(Long(headerBytes + regionList.Length + data.Count));
            data.AddRange(Words([rows.Length, wide | (isLong ? 0x8000 : 0), used.Length, .. used]));
            foreach (int[] row in rows)
            {
                for (int i = 0; i < row.Length; i++)
                {
                    data.AddRange(
                        (i < wide, isLong) switch
                        {
                            (true, true) => Long(row[i]),
                            (true, false) or (false, true) => Words(row[i]),
                            _ => [unchecked((byte)row[i])],
                        }
                    );
                }
            }
        }

        return [.. Words(1), .. Long(headerBytes), .. Words(lists.Length), .. offsets, .. regionList, .. data];
    }

    // HVAR, or VVAR when there are four maps: the advances, the near and far side bearings, and the origins.
    public static byte[] MetricsTable(byte[] store, params byte[]?[] maps)
    {
        var offsets = new List<byte>();
        var data = new List<byte>(store);
        int start = 8 + (4 * maps.Length);
        foreach (byte[]? map in maps)
        {
            offsets.AddRange(Long(map is null ? 0 : start + data.Count));
            data.AddRange(map ?? []);
        }

        return [.. Words(1, 0), .. Long(start), .. offsets, .. data];
    }

    // A map of two-byte entries, the row in the low 8 bits.
    public static byte[] IndexMap(params (int List, int Row)[] entries) =>
        [0, 0x17, .. Words(entries.Length), .. entries.SelectMany(entry => (byte[])[(byte)entry.List, (byte)entry.Row])];

    public static byte[] Mvar(byte[] store, params (string Tag, int List, int Row)[] values) =>
        [
            .. Words(1, 0, 0, 8, values.Length, 12 + (8 * values.Length)),
            .. values.SelectMany(value => (byte[])[.. Encoding.Latin1.GetBytes(value.Tag), .. Words(value.List, value.Row)]),
            .. store,
        ];

    public static byte[] Fractions(params float[] values) => Words([.. values.Select(value => (int)(value * 16_384))]);

    private static byte[] Fixed(float value) => Long((int)(value * 65_536));

    private static byte[] Packed(int[] values) =>
        [.. values.Chunk(64).SelectMany(run => (byte[])[(byte)(0x40 | (run.Length - 1)), .. Words(run)])];
}
