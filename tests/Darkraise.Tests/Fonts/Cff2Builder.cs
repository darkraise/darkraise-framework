using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

// Writes small CFF2 fonts by hand, programs with CffBuilder.Code.
internal sealed class Cff2Builder
{
    public required byte[][] Glyphs { get; init; }

    public byte[][] GlobalSubroutines { get; init; } = [];

    // Each font dictionary's operators in its private dictionary, and its subroutines.
    public (byte[] Private, byte[][] Subroutines)[] Parts { get; init; } = [([], [])];

    // The FDSelect; null leaves it out.
    public byte[]? Selection { get; init; }

    // The item variation store; null leaves it out.
    public byte[]? Store { get; init; }

    // Operators of the top dictionary after the ones written here, which they override.
    public byte[] TopEnd { get; init; } = [];

    // Bytes a later minor version may add to the header.
    public int ExtraHeader { get; init; }

    public byte[] Build()
    {
        byte[] global = Index(GlobalSubroutines);
        int headerBytes = 5 + ExtraHeader;
        int start = headerBytes + TopDict(0, 0, 0, 0).Length + global.Length;
        var data = new List<byte>();
        int glyphs = Place(Index(Glyphs));
        int store = Place(Store is null ? [] : [.. Words(Store.Length), .. Store]);
        byte[][] dicts =
        [
            .. Parts.Select(part =>
            {
                int length = part.Private.Length + (part.Subroutines.Length == 0 ? 0 : 6);
                int offset = Place(part.Subroutines.Length == 0 ? part.Private : [.. part.Private, .. Long5(length), 19]);
                if (part.Subroutines.Length > 0)
                    Place(Index(part.Subroutines));
                return (byte[])[.. Long5(length), .. Long5(offset), 18];
            }),
        ];
        int parts = Place(Index(dicts));
        byte[] top = TopDict(glyphs, store, parts, Place(Selection ?? []));
        return [2, 0, (byte)headerBytes, .. Words(top.Length), .. new byte[ExtraHeader], .. top, .. global, .. data];

        int Place(byte[] bytes)
        {
            int offset = start + data.Count;
            data.AddRange(bytes);
            return offset;
        }
    }

    // The font as the CFF2 table of an sfnt font that gives every glyph 500 units and a side bearing of 7.
    public SfntBuilder Wrap() =>
        new SfntBuilder()
            .Remove("glyf")
            .Remove("loca")
            .Set("maxp", [0, 0, 0x50, 0, .. Words(Glyphs.Length)])
            .Set("hhea", Header(800, -200, 0, 1))
            .Set("hmtx", Words([500, .. Enumerable.Repeat(7, Glyphs.Length)]))
            .Set("CFF2", Build());

    public static byte[] Index(params byte[][] entries)
    {
        if (entries.Length == 0)
            return [0, 0, 0, 0];

        var offsets = new List<byte>(Words(1));
        int next = 1;
        foreach (byte[] entry in entries)
            offsets.AddRange(Words(next += entry.Length));
        return [.. Long(entries.Length), 2, .. offsets, .. entries.SelectMany(entry => entry)];
    }

    private byte[] TopDict(int glyphs, int store, int parts, int selection) =>
        [
            .. Long5(glyphs),
            17,
            .. Long5(parts),
            12,
            36,
            .. Selection is null ? [] : (byte[])[.. Long5(selection), 12, 37],
            .. Store is null ? [] : (byte[])[.. Long5(store), 24],
            .. TopEnd,
        ];

    private static byte[] Long5(int value) => [29, .. Long(value)];
}
