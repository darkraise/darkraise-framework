using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Tests.Imaging.Formats.Raw.Fujifilm;

// A RAF made by hand: the header, Fujifilm's directory, and the data, with a TIFF structure or without one.
internal sealed class RafTestFile
{
    private const int DirectoryAt = 0x100;
    private const int DataAt = 0x1000;
    private const int StripAt = 0x200;
    private readonly List<(ushort Tag, byte[] Value)> _entries = [];
    private readonly List<(ushort Tag, uint[] Values)> _picture = [];

    public string Model { get; init; } = "X-Test";

    public bool HasSecondPicture { get; init; }

    public byte[] Data { get; init; } = [];

    public RafTestFile Entry(ushort tag, params ushort[] values)
    {
        byte[] bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), values[i]);
        return Bytes(tag, bytes);
    }

    public RafTestFile Bytes(ushort tag, params byte[] value)
    {
        _entries.Add((tag, value));
        return this;
    }

    // An entry of the picture's directory; the first one gives the file a TIFF structure.
    public RafTestFile Picture(ushort tag, params uint[] values)
    {
        _picture.Add((tag, values));
        return this;
    }

    public byte[] Build()
    {
        bool hasTiff = _picture.Count != 0;
        byte[] file = new byte[DataAt + (hasTiff ? StripAt : 0) + Data.Length];
        "FUJIFILMCCD-RAW "u8.CopyTo(file);
        Encoding.ASCII.GetBytes(Model).CopyTo(file, 0x1C);
        Long(file, 0x54, 0x94);
        Long(file, 0x5C, DirectoryAt);
        Long(file, 0x64, DataAt);
        Long(file, 0x78, HasSecondPicture ? DirectoryAt : 0u);
        Long(file, DirectoryAt, (uint)_entries.Count);
        int at = DirectoryAt + 4;
        foreach ((ushort tag, byte[] value) in _entries)
        {
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(at), tag);
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(at + 2), (ushort)value.Length);
            value.CopyTo(file, at + 4);
            at += 4 + value.Length;
        }

        if (hasTiff)
            WriteTiff(file.AsSpan(DataAt, StripAt));
        Data.CopyTo(file, file.Length - Data.Length);
        return file;
    }

    private void WriteTiff(Span<byte> tiff)
    {
        const int First = 8;
        const int Second = 32;
        const int Values = 0x100;
        const ushort Longs = 4;
        "II*\0"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff[4..], First);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff[First..], 1);
        WriteEntry(tiff[(First + 2)..], 0xF000, Longs, 1, Second);
        (ushort Tag, uint[] Values)[] entries = [.. _picture, ((ushort)0xF007, [StripAt])];
        BinaryPrimitives.WriteUInt16LittleEndian(tiff[Second..], (ushort)entries.Length);
        int valuesAt = Values;
        int at = Second + 2;
        foreach ((ushort tag, uint[] values) in entries.OrderBy(entry => entry.Tag))
        {
            WriteEntry(tiff[at..], tag, Longs, (uint)values.Length, values.Length == 1 ? values[0] : (uint)valuesAt);
            for (int i = 0; values.Length > 1 && i < values.Length; i++, valuesAt += 4)
                BinaryPrimitives.WriteUInt32LittleEndian(tiff[valuesAt..], values[i]);
            at += 12;
        }
    }

    private static void WriteEntry(Span<byte> entry, ushort tag, ushort type, uint count, uint value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(entry, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], type);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], count);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], value);
    }

    private static void Long(byte[] file, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), value);
}
