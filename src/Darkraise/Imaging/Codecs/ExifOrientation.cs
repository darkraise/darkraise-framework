using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs;

// Reads and writes tag 0x0112 of an EXIF block's IFD0, for every codec that carries EXIF. The block starts at its
// TIFF byte-order mark (no "Exif\0\0" header). Stamp writes a frame's orientation: an existing entry is rewritten in
// place; a missing one is added, unless the orientation is 1, by appending a copy of IFD0 that holds it and
// repointing the header, so no offset elsewhere in the block moves; with no block, a minimal one is built. A block
// that does not parse as a TIFF header and IFD0 is returned unchanged. The caller's array is never modified.
internal static class ExifOrientation
{
    private const int OrientationTag = 0x0112;
    private const int ShortType = 3;
    private const int EntrySize = 12;

    // IFD0 tag 0x0112, a SHORT. Any read outside the block or a value outside 1-8 gives 1.
    public static int Read(ReadOnlySpan<byte> exif)
    {
        int entry = FindEntry(exif, out bool little);
        if (entry < 0)
            return 1;
        if (U16(exif, entry + 2, little) != ShortType || U32(exif, entry + 4, little) < 1)
            return 1;
        uint value = U16(exif, entry + 8, little);
        return value is >= 1 and <= 8 ? (int)value : 1;
    }

    // The offset of IFD0's orientation entry, or -1. Stamp rewrites exactly the entry Read reads, so no block keeps a
    // stale orientation that Read would report.
    private static int FindEntry(ReadOnlySpan<byte> exif, out bool little)
    {
        little = false;
        if (exif.Length < 8)
            return -1;
        if (exif[0] == 0x49 && exif[1] == 0x49)
            little = true;
        else if (!(exif[0] == 0x4D && exif[1] == 0x4D))
            return -1;
        if (U16(exif, 2, little) != 42)
            return -1;
        long ifd = U32(exif, 4, little);
        if (ifd > exif.Length - 2)
            return -1;
        long entries = U16(exif, (int)ifd, little);
        for (long i = 0; i < entries; i++)
        {
            long entry = ifd + 2 + (i * EntrySize);
            if (entry > exif.Length - EntrySize)
                return -1;
            if (U16(exif, (int)entry, little) == OrientationTag)
                return (int)entry;
        }
        return -1;
    }

    private static uint U16(ReadOnlySpan<byte> data, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(data[at..]) : BinaryPrimitives.ReadUInt16BigEndian(data[at..]);

    private static uint U32(ReadOnlySpan<byte> data, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(data[at..]) : BinaryPrimitives.ReadUInt32BigEndian(data[at..]);

    public static byte[]? Stamp(byte[]? exif, int orientation)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(orientation, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(orientation, 8);
        if (exif is null || exif.Length == 0)
            return orientation == 1 ? exif : Minimal(orientation);
        int existing = FindEntry(exif, out bool little);
        if (existing >= 0)
        {
            byte[] stamped = (byte[])exif.Clone();
            WriteEntry(stamped.AsSpan(existing, EntrySize), orientation, little);
            return stamped;
        }
        if (!TryReadIfd0(exif, out little, out int ifd, out int count))
            return exif;

        int insertAt = count;
        for (int i = 0; i < count; i++)
        {
            if (Read16(exif, ifd + 2 + (i * EntrySize), little) > OrientationTag)
            {
                insertAt = i;
                break;
            }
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
