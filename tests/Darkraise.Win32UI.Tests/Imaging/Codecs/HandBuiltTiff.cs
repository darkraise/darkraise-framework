using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Imaging.Tests.Codecs;

// Classic TIFF structures (files and EXIF blocks) laid out here byte by byte, so a test does not check the metadata
// module's writer with itself. Element values are given big-endian and stored in the file's byte order.
internal static class HandBuiltTiff
{
    internal sealed record Field(ushort Tag, ushort Type, uint Count, byte[] Value)
    {
        // Bytes stored as they are in either byte order: the IPTC-IIM of tag 33723 is typed LONG but is not one.
        public bool Raw { get; init; }

        // The value is the offset of these bytes (a strip).
        public byte[]? Blob { get; init; }

        // The value is the offset of this directory.
        public Field[]? Target { get; init; }
    }

    internal static Field Ascii(ushort tag, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text + "\0");
        return new Field(tag, 2, (uint)bytes.Length, bytes);
    }

    internal static Field Short(ushort tag, params ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), values[i]);
        return new Field(tag, 3, (uint)values.Length, bytes);
    }

    internal static Field Long(ushort tag, uint value) => new(tag, 4, 1, BigEndian(value));

    internal static Field Rational(ushort tag, uint numerator, uint denominator) =>
        new(tag, 5, 1, [.. BigEndian(numerator), .. BigEndian(denominator)]);

    internal static Field Undefined(ushort tag, byte[] value) => new(tag, 7, (uint)value.Length, value);

    internal static Field Pointer(ushort tag, params Field[] directory) => new(tag, 4, 1, []) { Target = directory };

    internal static Field Strip(byte[] bytes) => new(273, 4, 1, []) { Blob = bytes };

    internal static Field Xmp(byte[] packet) => new(700, 1, (uint)packet.Length, packet);

    // Tag 33723 as TIFF writers store it: LONG, zero-padded to a whole number of them.
    internal static Field Iptc(byte[] iim)
    {
        byte[] padded = [.. iim, .. new byte[(4 - (iim.Length % 4)) % 4]];
        return new Field(33723, 4, (uint)(padded.Length / 4), padded) { Raw = true };
    }

    // The directory of a width x 1, 8-bit grey, uncompressed one-strip image with the resolution tags WIC writes.
    internal static Field[] Image(byte[] strip, params Field[] metadata) =>
        [
            Long(256, (uint)strip.Length),
            Long(257, 1),
            Short(258, 8),
            Short(259, 1),
            Short(262, 1),
            Strip(strip),
            Short(277, 1),
            Long(278, 1),
            Long(279, (uint)strip.Length),
            Rational(282, 96, 1),
            Rational(283, 96, 1),
            Short(296, 2),
            .. metadata,
        ];

    internal static byte[] Build(bool little, Field[] ifd0, Field[]? ifd1 = null)
    {
        var file = new List<byte>(little ? "II*\0"u8.ToArray() : "MM\0*"u8.ToArray());
        file.AddRange(InOrder(BigEndian(8), 4, little));
        Write(file, little, ifd0, ifd1);
        return [.. file];
    }

    private static uint Write(List<byte> file, bool little, Field[] fields, Field[]? next)
    {
        Field[] sorted = [.. fields.OrderBy(f => f.Tag)];
        int at = file.Count;
        file.AddRange(new byte[2 + (sorted.Length * 12) + 4]);
        Put(file, at, InOrder(BigEndian((uint)sorted.Length)[2..], 2, little));
        for (int i = 0; i < sorted.Length; i++)
        {
            Field field = sorted[i];
            byte[] value =
                field.Target is { } directory ? InOrder(BigEndian(Write(file, little, directory, null)), 4, little)
                : field.Blob is { } blob ? InOrder(BigEndian(Append(file, blob)), 4, little)
                : field.Raw ? field.Value
                : InOrder(field.Value, UnitSize(field.Type), little);
            int entry = at + 2 + (i * 12);
            Put(file, entry, InOrder(BigEndian(field.Tag)[2..], 2, little));
            Put(file, entry + 2, InOrder(BigEndian(field.Type)[2..], 2, little));
            Put(file, entry + 4, InOrder(BigEndian(field.Count), 4, little));
            Put(file, entry + 8, value.Length <= 4 ? value : InOrder(BigEndian(Append(file, value)), 4, little));
        }
        if (next is not null)
            Put(file, at + 2 + (sorted.Length * 12), InOrder(BigEndian(Write(file, little, next, null)), 4, little));
        return (uint)at;
    }

    private static uint Append(List<byte> file, byte[] bytes)
    {
        uint at = (uint)file.Count;
        file.AddRange(bytes);
        if ((file.Count & 1) != 0)
            file.Add(0);
        return at;
    }

    private static void Put(List<byte> file, int at, byte[] bytes) => bytes.CopyTo(CollectionsMarshal.AsSpan(file)[at..]);

    private static byte[] BigEndian(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] InOrder(byte[] bigEndian, int unit, bool little)
    {
        byte[] bytes = [.. bigEndian];
        if (little)
        {
            for (int i = 0; i + unit <= bytes.Length; i += unit)
                bytes.AsSpan(i, unit).Reverse();
        }
        return bytes;
    }

    private static int UnitSize(ushort type) =>
        type switch
        {
            3 or 8 => 2,
            4 or 5 or 9 or 10 or 11 or 13 => 4,
            12 => 8,
            _ => 1,
        };
}
