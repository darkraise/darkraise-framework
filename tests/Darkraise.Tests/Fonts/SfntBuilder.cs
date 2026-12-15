using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Tests.Fonts;

// Writes small fonts by hand: a two-glyph TrueType face whose tables a test replaces, removes or adds.
internal sealed class SfntBuilder
{
    private readonly List<(string Tag, byte[] Data)> _tables = [];

    public SfntBuilder()
    {
        Set("head", Head());
        Set("maxp", [0, 1, 0, 0, 0, 2]);
        Set("hhea", Header(800, -200, 90, 1));
        Set("hmtx", Words(500, 10, 20));
        Set("glyf", []);
        Set("loca", Words(0, 0, 0));
    }

    public int Count => _tables.Count;

    public SfntBuilder Set(string tag, byte[] data)
    {
        Remove(tag);
        _tables.Add((tag, data));
        return this;
    }

    public SfntBuilder Add(string tag, byte[] data)
    {
        _tables.Add((tag, data));
        return this;
    }

    public SfntBuilder Remove(string tag)
    {
        _tables.RemoveAll(table => table.Tag == tag);
        return this;
    }

    // Replaces the glyphs. Glyph i is 500 + 10·i wide and its side bearing is its left edge, so it is drawn where it is
    // written.
    public SfntBuilder Glyphs(params byte[][] glyphs)
    {
        var data = new List<byte>();
        var offsets = new List<int> { 0 };
        var metrics = new List<int>();
        foreach (byte[] glyph in glyphs)
        {
            data.AddRange(glyph);
            data.AddRange(new byte[data.Count % 2]);
            offsets.Add(data.Count / 2);
            metrics.AddRange([
                500 + (10 * (offsets.Count - 2)),
                glyph.Length < 4 ? 0 : BinaryPrimitives.ReadInt16BigEndian(glyph.AsSpan(2)),
            ]);
        }

        return Set("maxp", Words(1, 0, glyphs.Length))
            .Set("hhea", Header(800, -200, 90, glyphs.Length))
            .Set("hmtx", Words([.. metrics]))
            .Set("glyf", [.. data])
            .Set("loca", Words([.. offsets]));
    }

    public byte[] Build() => Collect(0);

    // A collection that names the same face `count` times.
    public byte[] BuildCollection(int count)
    {
        byte[] header =
        [
            .. "ttcf"u8,
            .. Words(1, 0, 0, count),
            .. Enumerable.Repeat(Long(12 + (4 * count)), count).SelectMany(b => b),
        ];
        return [.. header, .. Collect(header.Length)];
    }

    // A collection whose members each have a directory of their own over the same tables, where member i declares the
    // named table i bytes shorter, so no two members name the same table.
    public byte[] BuildOverlappingCollection(int count, string shortened)
    {
        int directory = 12 + (16 * _tables.Count);
        int header = 12 + (4 * count);
        byte[] face = Collect(header + (directory * (count - 1)));
        int entry = 12 + (16 * _tables.FindIndex(table => table.Tag == shortened)) + 12;
        uint length = BinaryPrimitives.ReadUInt32BigEndian(face.AsSpan(entry));
        var data = new List<byte>([.. "ttcf"u8, .. Words(1, 0, 0, count)]);
        for (int i = 0; i < count; i++)
            data.AddRange(Long(header + (directory * i)));
        for (int i = 0; i < count; i++)
        {
            byte[] member = face[..directory];
            Long(length - i).CopyTo(member, entry);
            data.AddRange(member);
        }

        return [.. data, .. face[directory..]];
    }

    public static byte[] Words(params int[] values)
    {
        var bytes = new byte[2 * values.Length];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2 * i), unchecked((ushort)values[i]));
        return bytes;
    }

    public static byte[] Head(int unitsPerEm = 1000, int macStyle = 0, int offsetFormat = 0) =>
        Words([0, 1, .. new int[7], unitsPerEm, .. new int[8], -5, -6, 7, 8, macStyle, 0, 0, offsetFormat, 0]);

    public static byte[] Header(int ascender, int descender, int lineGap, int metrics) =>
        Words([1, 0, ascender, descender, lineGap, .. new int[12], metrics]);

    public static byte[] Names(params (int Platform, int Encoding, int Language, int NameId, byte[] Text)[] names)
    {
        var records = new List<byte>(Words(0, names.Length, 6 + (12 * names.Length)));
        var storage = new List<byte>();
        foreach ((int platform, int encoding, int language, int nameId, byte[] text) in names)
        {
            records.AddRange(Words(platform, encoding, language, nameId, text.Length, storage.Count));
            storage.AddRange(text);
        }

        return [.. records, .. storage];
    }

    public static byte[] Cmap(params (int Platform, int Encoding, byte[] Subtable)[] subtables)
    {
        var records = new List<byte>(Words(0, subtables.Length));
        var data = new List<byte>();
        foreach ((int platform, int encoding, byte[] subtable) in subtables)
        {
            records.AddRange([.. Words(platform, encoding), .. Long(4 + (8 * subtables.Length) + data.Count)]);
            data.AddRange(subtable);
        }

        return [.. records, .. data];
    }

    // A format 12 subtable, or a format 13 one, whose groups are in the order given.
    public static byte[] Groups(int format, params (long First, long Last, long Glyph)[] groups) =>
        [
            .. Words(format, 0),
            .. Long(16 + (12 * groups.Length)),
            .. Long(0),
            .. Long(groups.Length),
            .. groups.SelectMany(group => (byte[])[.. Long(group.First), .. Long(group.Last), .. Long(group.Glyph)]),
        ];

    public static byte[] Post(int version, params byte[] names) => [.. Long(version), .. new byte[28], .. names];

    public static byte[] Utf16(string text) => Encoding.BigEndianUnicode.GetBytes(text);

    public static byte[] Long(long value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
        return bytes;
    }

    private byte[] Collect(int origin)
    {
        var directory = new List<byte>([0, 1, 0, 0, .. Words(_tables.Count, 0, 0, 0)]);
        var data = new List<byte>();
        int start = origin + 12 + (16 * _tables.Count);
        foreach ((string tag, byte[] table) in _tables)
        {
            directory.AddRange([
                .. Encoding.Latin1.GetBytes(tag),
                0,
                0,
                0,
                0,
                .. Long(start + data.Count),
                .. Long(table.Length),
            ]);
            data.AddRange(table);
        }

        return [.. directory, .. data];
    }
}
