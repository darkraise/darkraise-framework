using System.Buffers.Binary;
using System.IO.Compression;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

// Packs an sfnt font as WOFF.
internal sealed class WoffBuilder
{
    public required byte[] Font { get; init; }

    public bool Compresses { get; init; } = true;

    public byte[] Metadata { get; init; } = [];

    public byte[] PrivateData { get; init; } = [];

    // Where in the file the directory's fields of a table are, from its place in the font's own directory.
    public static int Entry(int table) => 44 + (20 * table);

    public byte[] Build()
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(Font.AsSpan(4));
        var directory = new List<byte>();
        var data = new List<byte>();
        int start = 44 + (20 * count);
        int unpacked = 12 + (16 * count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> record = Font.AsSpan(12 + (16 * i), 16);
            int offset = BinaryPrimitives.ReadInt32BigEndian(record[8..]);
            int length = BinaryPrimitives.ReadInt32BigEndian(record[12..]);
            byte[] table = Font[offset..(offset + length)];
            byte[] packed = Pack(table);
            if (!Compresses || packed.Length >= length)
                packed = table;
            directory.AddRange([
                .. record[..4],
                .. Long(start + data.Count),
                .. Long(packed.Length),
                .. Long(length),
                .. Long(0),
            ]);
            data.AddRange(packed);
            Pad();
            unpacked += (length + 3) / 4 * 4;
        }

        int metadata = Append(Metadata);
        if (PrivateData.Length > 0)
            Pad();
        int privateData = Append(PrivateData);
        return
        [
            .. "wOFF"u8,
            .. Font[..4],
            .. Long(start + data.Count),
            .. Words(count, 0),
            .. Long(unpacked),
            .. Words(1, 0),
            .. Long(metadata),
            .. Long(Metadata.Length),
            .. Long(Metadata.Length),
            .. Long(privateData),
            .. Long(PrivateData.Length),
            .. directory,
            .. data,
        ];

        void Pad() => data.AddRange(new byte[-data.Count & 3]);

        int Append(byte[] block)
        {
            int offset = block.Length == 0 ? 0 : start + data.Count;
            data.AddRange(block);
            return offset;
        }
    }

    public static byte[] Pack(byte[] table)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.SmallestSize))
            zlib.Write(table);
        return packed.ToArray();
    }
}
