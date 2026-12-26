using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

// The cuts of Canon's files, the readers and the ways to damage a file.
internal static class CanonFiles
{
    public const string Part = "canon";

    public static VendorCase Case(string id) => VendorCase.Load(Part).Single(item => item.Id == id);

    // The CR3 cuts are of the part whose decoder reads them.
    public static VendorCase Cr3Case(string id) => VendorCase.Load("libraw").Single(item => item.Id == id);

    public static IRawFormatReader Reader(string extension) =>
        extension switch
        {
            ".crw" => new CanonCrwReader(),
            ".cr3" => new CanonCr3Reader(),
            _ => new CanonCr2Reader(),
        };

    // A little-endian maker note of 16-bit numbers, except those of a tag in `longs`.
    public static MakerNote Note(params (ushort Tag, long[] Values)[] entries)
    {
        const int EntryBytes = 12;
        int data = 2 + entries.Length * EntryBytes;
        byte[] bytes = new byte[data + entries.Sum(entry => entry.Values.Length * 4)];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            (ushort tag, long[] values) = entries[i];
            bool isShort = values.All(value => value <= ushort.MaxValue);
            int size = isShort ? 2 : 4;
            Span<byte> entry = bytes.AsSpan(2 + i * EntryBytes);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], isShort ? (ushort)3 : (ushort)4);
            BinaryPrimitives.WriteInt32LittleEndian(entry[4..], values.Length);
            BinaryPrimitives.WriteInt32LittleEndian(entry[8..], data);
            Span<byte> place = values.Length * size <= 4 ? entry[8..] : bytes.AsSpan(data);
            for (int k = 0; k < values.Length; k++)
            {
                if (isShort)
                    BinaryPrimitives.WriteUInt16LittleEndian(place[(k * 2)..], (ushort)values[k]);
                else
                    BinaryPrimitives.WriteUInt32LittleEndian(place[(k * 4)..], (uint)values[k]);
            }

            data += values.Length * 4;
        }

        IByteSource source = CameraStream.Source(bytes);
        return MakerNote.Open(source, 0, bytes.Length, 0, true, "Canon", CameraStream.Context())!;
    }

    // Another file with some bytes changed, or cut short.
    public sealed class Damaged(IByteSource inner, long length, params (long Offset, byte Value)[] changes) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int count = inner.ReadAt(offset, destination[..(int)Math.Clamp(length - offset, 0, destination.Length)]);
            foreach ((long at, byte value) in changes)
            {
                if (at >= offset && at < offset + count)
                    destination[(int)(at - offset)] = value;
            }

            return count;
        }

        public void Dispose() => inner.Dispose();
    }
}
