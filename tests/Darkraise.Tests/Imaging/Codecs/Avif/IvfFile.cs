using System.Buffers.Binary;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The temporal units of a corpus stream, as av1_headers.py read_units splits them: an IVF file's frames ("DKIF", the
// header length at offset 6, then a 12-byte frame header before each frame), else the whole file as one unit.
internal static class IvfFile
{
    internal static List<byte[]> Units(byte[] data)
    {
        if (data.Length < 4 || !data.AsSpan(0, 4).SequenceEqual("DKIF"u8))
            return [data];
        var units = new List<byte[]>();
        int at = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6));
        while (at + 12 <= data.Length)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
            if (size > (uint)(data.Length - at - 12))
                throw new InvalidDataException("An IVF frame runs past the end of the file.");
            units.Add(data.AsSpan(at + 12, (int)size).ToArray());
            at += 12 + (int)size;
        }

        return units;
    }
}
