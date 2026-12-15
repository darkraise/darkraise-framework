using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

// A table as it is packed. `Lengths` replaces what the directory says of its lengths.
internal sealed record Woff2Entry(string Tag, byte[] Data, int Version = 0, int? Length = null, byte[]? Lengths = null);

// Packs tables as WOFF2. Nothing is checked or worked out from the tables, so each part can be wrong alone.
internal sealed class Woff2Builder
{
    public const int HeaderBytes = 48;

    public required IReadOnlyList<Woff2Entry> Tables { get; init; }

    // The directory of a collection's members, after its version.
    public byte[]? Collection { get; init; }

    public int CollectionVersion { get; init; } = 0x00010000;

    public string Flavor { get; init; } = "\0\u0001\0\0";

    public byte[] Metadata { get; init; } = [];

    public byte[] PrivateData { get; init; } = [];

    public Func<byte[], byte[]> Compress { get; init; } = Pack;

    // The tables of an sfnt font as they are.
    public static Woff2Entry[] Plain(byte[] font) =>
        [
            .. Enumerable
                .Range(0, BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4)))
                .Select(i =>
                {
                    ReadOnlySpan<byte> record = font.AsSpan(12 + (16 * i), 16);
                    int offset = BinaryPrimitives.ReadInt32BigEndian(record[8..]);
                    int length = BinaryPrimitives.ReadInt32BigEndian(record[12..]);
                    string tag = Encoding.Latin1.GetString(record[..4]);
                    return new Woff2Entry(tag, font[offset..(offset + length)], tag is "glyf" or "loca" ? 3 : 0);
                }),
        ];

    // One member of a collection: the places of its tables.
    public static byte[] Member(params int[] places) => [(byte)places.Length, 0, 1, 0, 0, .. places.Select(place => (byte)place)];

    public static byte[] Base128(int value)
    {
        var bytes = new List<byte> { (byte)(value & 0x7F) };
        for (int left = value >> 7; left > 0; left >>= 7)
            bytes.Insert(0, (byte)(0x80 | (left & 0x7F)));
        return [.. bytes];
    }

    public static byte[] Pack(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var brotli = new BrotliStream(packed, CompressionLevel.SmallestSize))
            brotli.Write(data);
        return packed.ToArray();
    }

    // The font as FontWoff2Target takes it: the tables as they are, from where the header says.
    public byte[] BuildUnpacked()
    {
        byte[] directory = Directory();
        byte[] file = [.. new byte[HeaderBytes], .. directory, .. Tables.SelectMany(table => table.Data)];
        Header(file.Length, HeaderBytes + directory.Length, 0, 0).CopyTo(file, 0);
        "wOFu"u8.CopyTo(file);
        return file;
    }

    public byte[] Build()
    {
        byte[] stream = Compress([.. Tables.SelectMany(table => table.Data)]);
        var file = new List<byte>([.. new byte[HeaderBytes], .. Directory()]);
        file.AddRange(stream);
        Pad();
        int metadata = Append(Metadata);
        if (PrivateData.Length > 0)
            Pad();
        int privateData = Append(PrivateData);
        byte[] built = [.. file];
        Header(built.Length, stream.Length, metadata, privateData).CopyTo(built, 0);
        return built;

        void Pad() => file.AddRange(new byte[-file.Count & 3]);

        int Append(byte[] block)
        {
            int offset = block.Length == 0 ? 0 : file.Count;
            file.AddRange(block);
            return offset;
        }
    }

    private byte[] Directory()
    {
        var directory = new List<byte>();
        foreach (Woff2Entry table in Tables)
        {
            directory.Add((byte)(0x3F | (table.Version << 6)));
            directory.AddRange(Encoding.Latin1.GetBytes(table.Tag));
            bool isTransformed = table.Version == (table.Tag is "glyf" or "loca" ? 0 : 1);
            directory.AddRange(
                table.Lengths
                    ?? [.. Base128(table.Length ?? table.Data.Length), .. isTransformed ? Base128(table.Data.Length) : []]
            );
        }

        if (Collection is not null)
            directory.AddRange([.. Long(CollectionVersion), .. Collection]);
        return [.. directory];
    }

    private byte[] Header(int length, int stream, int metadata, int privateData) =>
        [
            .. "wOF2"u8,
            .. Collection is null ? Encoding.Latin1.GetBytes(Flavor) : "ttcf"u8,
            .. Long(length),
            .. Words(Tables.Count, 0),
            .. Long(0),
            .. Long(stream),
            .. Words(1, 0),
            .. Long(metadata),
            .. Long(Metadata.Length),
            .. Long(Metadata.Length),
            .. Long(privateData),
            .. Long(PrivateData.Length),
        ];
}

// Writes the transformed glyf table, glyph by glyph or stream by stream.
internal sealed class TransformedGlyf
{
    private readonly List<int> _boxed = [];
    private readonly List<int> _overlapping = [];

    public int Count { get; set; }

    public bool IsLong { get; init; }

    public bool HasOverlaps { get; set; }

    public List<byte> Contours { get; } = [];

    public List<byte> Points { get; } = [];

    public List<byte> Flags { get; } = [];

    public List<byte> Coordinates { get; } = [];

    public List<byte> Components { get; } = [];

    public List<byte> Boxes { get; } = [];

    public List<byte> Instructions { get; } = [];

    public int LocaLength => (Count + 1) * (IsLong ? 4 : 2);

    public TransformedGlyf Empty(bool hasBox = false)
    {
        Contours.AddRange([0, 0]);
        return Next(hasBox ? [0, 0, 0, 0] : null);
    }

    // A glyph of points that each have a flag and its one to four bytes.
    public TransformedGlyf Simple(
        int[] contours,
        (int Flag, byte[] Step)[] points,
        byte[]? instructions = null,
        int[]? box = null,
        bool overlaps = false
    )
    {
        Contours.AddRange(Words(contours.Length));
        foreach (int count in contours)
            Points.AddRange(Short(count));
        foreach ((int flag, byte[] step) in points)
        {
            Flags.Add((byte)flag);
            Coordinates.AddRange(step);
        }

        Coordinates.AddRange(Short(instructions?.Length ?? 0));
        Instructions.AddRange(instructions ?? []);
        if (overlaps)
        {
            HasOverlaps = true;
            _overlapping.Add(Count);
        }

        return Next(box);
    }

    public TransformedGlyf Composite(byte[] components, int[]? box, byte[]? instructions = null)
    {
        Contours.AddRange([0xFF, 0xFF]);
        Components.AddRange(components);
        if (instructions is not null)
        {
            Coordinates.AddRange(Short(instructions.Length));
            Instructions.AddRange(instructions);
        }

        return Next(box);
    }

    public byte[] Build()
    {
        byte[] bitmap = Bitmap(_boxed, (Count + 31) / 32 * 4);
        byte[][] streams =
        [
            [.. Contours],
            [.. Points],
            [.. Flags],
            [.. Coordinates],
            [.. Components],
            [.. bitmap, .. Boxes],
            [.. Instructions],
        ];
        return
        [
            .. Words(0, HasOverlaps ? 1 : 0, Count, IsLong ? 1 : 0),
            .. streams.SelectMany(stream => Long(stream.Length)),
            .. streams.SelectMany(stream => stream),
            .. HasOverlaps ? Bitmap(_overlapping, (Count + 7) / 8) : [],
        ];
    }

    // A whole font around the glyphs, whose advances and side bearings are packed as they are or as `hmtx` says.
    public Woff2Entry[] Font(int? length = null, int? metrics = null, byte[]? hmtx = null)
    {
        int full = metrics ?? Count;
        byte[] plain = Words([.. Enumerable.Range(0, full + Count).Select(i => i < 2 * full && i % 2 == 0 ? 500 + i : 7)]);
        return
        [
            new("head", Head(offsetFormat: IsLong ? 1 : 0)),
            new("maxp", Words(1, 0, Count)),
            new("hhea", Header(800, -200, 90, full)),
            hmtx is null ? new("hmtx", plain) : new("hmtx", hmtx, Version: 1, Length: plain.Length),
            new("glyf", Build(), Length: length ?? 1_000),
            new("loca", [], Length: LocaLength),
            new("name", Names((3, 1, 0x0409, 1, Utf16("Family")))),
        ];
    }

    public static byte[] Short(int value) =>
        value < 253 ? [(byte)value]
        : value < 506 ? [255, (byte)(value - 253)]
        : value < 762 ? [254, (byte)(value - 506)]
        : [253, .. Words(value)];

    private static byte[] Bitmap(List<int> glyphs, int length)
    {
        byte[] bitmap = new byte[length];
        foreach (int glyph in glyphs)
            bitmap[glyph / 8] |= (byte)(0x80 >> (glyph % 8));
        return bitmap;
    }

    private TransformedGlyf Next(int[]? box)
    {
        if (box is not null)
        {
            _boxed.Add(Count);
            Boxes.AddRange(Words(box));
        }

        Count++;
        return this;
    }
}
