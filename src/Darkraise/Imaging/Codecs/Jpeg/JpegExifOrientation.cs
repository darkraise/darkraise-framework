using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Jpeg;

// Writes a frame's orientation into tag 0x0112 of an EXIF block's IFD0 (spec §5): an existing entry is rewritten in
// place; a missing one is added, unless the orientation is 1, by appending a copy of IFD0 that holds it and
// repointing the header, so no offset elsewhere in the block moves; with no block, a minimal one is built. A block
// that does not parse as a TIFF header and IFD0 is returned unchanged. The caller's array is never modified.
internal static class JpegExifOrientation
{
    private const int OrientationTag = 0x0112;
    private const int ShortType = 3;
    private const int EntrySize = 12;

    public static byte[]? Stamp(byte[]? exif, int orientation)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(orientation, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(orientation, 8);
        if (exif is null || exif.Length == 0)
            return orientation == 1 ? exif : Minimal(orientation);
        if (!TryReadIfd0(exif, out bool little, out int ifd, out int count))
            return exif;

        int insertAt = count;
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + (i * EntrySize);
            int tag = Read16(exif, entry, little);
            if (tag == OrientationTag)
            {
                byte[] stamped = (byte[])exif.Clone();
                WriteEntry(stamped.AsSpan(entry, EntrySize), orientation, little);
                return stamped;
            }
            if (tag > OrientationTag && insertAt == count)
                insertAt = i;
        }
        if (orientation == 1 || count == ushort.MaxValue)
            return exif;

        int start = (exif.Length + 1) & ~1;
        byte[] result = new byte[start + 2 + ((count + 1) * EntrySize) + 4];
        exif.CopyTo(result, 0);
        Write32(result.AsSpan(4), (uint)start, little);
        Write16(result.AsSpan(start), count + 1, little);
        ReadOnlySpan<byte> entries = exif.AsSpan(ifd + 2, count * EntrySize);
        Span<byte> copy = result.AsSpan(start + 2);
        entries[..(insertAt * EntrySize)].CopyTo(copy);
        WriteEntry(copy.Slice(insertAt * EntrySize, EntrySize), orientation, little);
        entries[(insertAt * EntrySize)..].CopyTo(copy[((insertAt + 1) * EntrySize)..]);
        exif.AsSpan(ifd + 2 + (count * EntrySize), 4).CopyTo(copy[((count + 1) * EntrySize)..]);
        return result;
    }

    private static byte[] Minimal(int orientation)
    {
        byte[] block = [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00, .. new byte[EntrySize], 0, 0, 0, 0];
        WriteEntry(block.AsSpan(10, EntrySize), orientation, little: true);
        return block;
    }

    private static bool TryReadIfd0(byte[] exif, out bool little, out int ifd, out int count)
    {
        little = false;
        ifd = 0;
        count = 0;
        if (exif.Length < 8)
            return false;
        if (exif[0] == 0x49 && exif[1] == 0x49 && exif[2] == 0x2A && exif[3] == 0x00)
            little = true;
        else if (!(exif[0] == 0x4D && exif[1] == 0x4D && exif[2] == 0x00 && exif[3] == 0x2A))
            return false;
        uint offset = little
            ? BinaryPrimitives.ReadUInt32LittleEndian(exif.AsSpan(4))
            : BinaryPrimitives.ReadUInt32BigEndian(exif.AsSpan(4));
        if (offset < 8 || offset > (uint)exif.Length - 2)
            return false;
        ifd = (int)offset;
        count = Read16(exif, ifd, little);
        return ifd + 2L + ((long)count * EntrySize) + 4 <= exif.Length;
    }

    private static void WriteEntry(Span<byte> entry, int orientation, bool little)
    {
        entry.Clear();
        Write16(entry, OrientationTag, little);
        Write16(entry[2..], ShortType, little);
        Write32(entry[4..], 1, little);
        Write16(entry[8..], orientation, little);
    }

    private static int Read16(byte[] data, int offset, bool little) =>
        little
            ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset))
            : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));

    private static void Write16(Span<byte> destination, int value, bool little)
    {
        if (little)
            BinaryPrimitives.WriteUInt16LittleEndian(destination, (ushort)value);
        else
            BinaryPrimitives.WriteUInt16BigEndian(destination, (ushort)value);
    }

    private static void Write32(Span<byte> destination, uint value, bool little)
    {
        if (little)
            BinaryPrimitives.WriteUInt32LittleEndian(destination, value);
        else
            BinaryPrimitives.WriteUInt32BigEndian(destination, value);
    }
}
