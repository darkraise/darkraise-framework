using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Shaping;

// GSUB and GPOS tables written by hand: version 1.0, one script, DFLT unless another is named, whose default language system lists every feature
// in order. The lookup list comes before the feature list, and features given the same lookup array share one Feature
// table placed last, so a feature of 65,535 lookups needs no offset past 16 bits.
internal static class LayoutTables
{
    public sealed record Lookup(int Type, int Flag, params byte[][] Subtables);

    public static byte[] Table((string Tag, int[] Lookups)[] features, params Lookup[] lookups) =>
        Table("DFLT", features, lookups);

    // The same table under another script tag, which picks the script's shaper where DFLT would pick the default one.
    public static byte[] Table(string script, (string Tag, int[] Lookups)[] features, params Lookup[] lookups)
    {
        byte[] scripts =
        [
            .. Words(1),
            .. System.Text.Encoding.ASCII.GetBytes(script),
            .. Words(8, 4, 0, 0, 0xFFFF, features.Length),
            .. Words([.. Enumerable.Range(0, features.Length)]),
        ];

        var lookupList = new List<byte>(Words(lookups.Length));
        var bodies = new List<byte[]>();
        int at = 2 + (2 * lookups.Length);
        foreach (Lookup lookup in lookups)
        {
            lookupList.AddRange(Words(at));
            var body = new List<byte>(Words(lookup.Type, lookup.Flag, lookup.Subtables.Length));
            int subtableAt = 6 + (2 * lookup.Subtables.Length);
            foreach (byte[] subtable in lookup.Subtables)
            {
                body.AddRange(Words(subtableAt));
                subtableAt += Even(subtable).Length;
            }

            foreach (byte[] subtable in lookup.Subtables)
            {
                body.AddRange(Even(subtable));
            }

            bodies.Add([.. body]);
            at += body.Count;
        }

        foreach (byte[] body in bodies)
        {
            lookupList.AddRange(body);
        }

        var shared = new List<int[]>();
        foreach ((_, int[] indices) in features)
        {
            if (!shared.Contains(indices))
            {
                shared.Add(indices);
            }
        }

        var featureList = new List<byte>(Words(features.Length));
        var offsets = new int[shared.Count];
        int featureAt = 2 + (6 * features.Length);
        for (int i = 0; i < shared.Count; i++)
        {
            offsets[i] = featureAt;
            featureAt += 4 + (2 * shared[i].Length);
        }

        foreach ((string tag, int[] indices) in features)
        {
            featureList.AddRange(System.Text.Encoding.ASCII.GetBytes(tag.PadRight(4)));
            featureList.AddRange(Words(offsets[shared.IndexOf(indices)]));
        }

        foreach (int[] indices in shared)
        {
            featureList.AddRange(Words(0, indices.Length));
            featureList.AddRange(Words(indices));
        }

        int lookupsAt = 10 + scripts.Length;
        int featuresAt = lookupsAt + lookupList.Count;
        return [.. Words(1, 0, 10, featuresAt, lookupsAt), .. scripts, .. lookupList, .. featureList];
    }

    // Coverage format 1 of the glyphs, in order.
    public static byte[] Coverage(params int[] glyphs) => [.. Words(1, glyphs.Length), .. Words([.. glyphs.Order()])];

    // GSUB SingleSubst format 2: each glyph of the pairs to its substitute.
    public static byte[] Single(params (int From, int To)[] pairs)
    {
        (int From, int To)[] sorted = [.. pairs.OrderBy(pair => pair.From)];
        return
        [
            .. Words(2, 6 + (2 * sorted.Length), sorted.Length),
            .. Words([.. sorted.Select(pair => pair.To)]),
            .. Coverage([.. sorted.Select(pair => pair.From)]),
        ];
    }

    // GSUB MultipleSubst format 1: each glyph to its sequence.
    public static byte[] Multiple(params (int From, int[] To)[] sequences)
    {
        (int From, int[] To)[] sorted = [.. sequences.OrderBy(sequence => sequence.From)];
        int at = 6 + (2 * sorted.Length);
        var header = new List<int> { 1, 0, sorted.Length };
        var data = new List<byte>();
        foreach ((_, int[] to) in sorted)
        {
            header.Add(at + data.Count);
            data.AddRange(Words(to.Length));
            data.AddRange(Words(to));
        }

        header[1] = at + data.Count;
        return [.. Words([.. header]), .. data, .. Coverage([.. sorted.Select(sequence => sequence.From)])];
    }

    // Context format 3 (GSUB 5, GPOS 7): glyphCount positions each covered by the one glyph, and the lookup records.
    public static byte[] Context(int glyph, int glyphCount, params (int Sequence, int Lookup)[] records)
    {
        int coverage = 6 + (2 * glyphCount) + (4 * records.Length);
        return
        [
            .. Words(3, glyphCount, records.Length),
            .. Words([.. Enumerable.Repeat(coverage, glyphCount)]),
            .. Words([.. records.SelectMany(record => new[] { record.Sequence, record.Lookup })]),
            .. Coverage(glyph),
        ];
    }

    // GPOS CursivePos format 1: the glyph's entry anchor at (0, 0) and its exit anchor at (exitX, exitY).
    public static byte[] Cursive(int glyph, int exitX, int exitY) =>
        [.. Words(1, 22, 1, 10, 16), .. Words(1, 0, 0), .. Words(1, exitX, exitY), .. Coverage(glyph)];

    // GPOS CursivePosFormat1 of the glyphs, each with its entry and exit anchors; a missing anchor is a Null offset.
    public static byte[] Cursive(params (int Glyph, (int X, int Y)? Entry, (int X, int Y)? Exit)[] records)
    {
        var sorted = records.OrderBy(record => record.Glyph).ToArray();
        int anchors = 6 + (4 * sorted.Length);
        var offsets = new List<int>();
        var data = new List<byte>();
        foreach ((_, (int X, int Y)? entry, (int X, int Y)? exit) in sorted)
        {
            foreach ((int X, int Y)? anchor in new[] { entry, exit })
            {
                offsets.Add(anchor is null ? 0 : anchors + data.Count);
                if (anchor is { } point)
                {
                    data.AddRange(Words(1, point.X, point.Y));
                }
            }
        }

        return
        [
            .. Words(1, anchors + data.Count, sorted.Length),
            .. Words([.. offsets]),
            .. data,
            .. Coverage([.. sorted.Select(record => record.Glyph)]),
        ];
    }

    private static byte[] Even(byte[] data) => data.Length % 2 == 0 ? data : [.. data, 0];
}
