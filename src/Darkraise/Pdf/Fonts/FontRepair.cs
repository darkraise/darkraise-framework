using System.Buffers.Binary;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Pdf.Fonts;

/// <summary>Writes a damaged TrueType or OpenType font again without what is wrong in it.</summary>
/// <remarks>
/// Programs that take fonts apart to embed them leave tables out, cut them short or let the glyphs' places run
/// backwards. The fonts still show, because other readers look at a glyph only when it is asked for.
/// </remarks>
internal static class FontRepair
{
    private const int HeaderBytes = 12;
    private const int RecordBytes = 16;
    private const int HeadBytes = 54;
    private const int DefaultUnitsPerEm = 1000;

    /// <summary>The font without its damage; null when it is no such font, or too little of it is left.</summary>
    internal static byte[]? Repair(ReadOnlySpan<byte> font)
    {
        if (font.Length < HeaderBytes || !SfntTag.IsFace(BinaryPrimitives.ReadUInt32BigEndian(font)))
            return null;
        SortedDictionary<uint, byte[]> tables = ReadTables(font);
        if (
            !tables.TryGetValue(SfntTag.Head, out byte[]? head)
            || head.Length < HeadBytes
            || !tables.TryGetValue(SfntTag.Maxp, out byte[]? maxp)
            || maxp.Length < 6
        )
            return null;
        if (BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(18)) is < 16 or > 16_384)
            BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18), DefaultUnitsPerEm);
        if (tables.TryGetValue(SfntTag.Glyf, out byte[]? glyphs) && tables.TryGetValue(SfntTag.Loca, out byte[]? places))
        {
            int count = BinaryPrimitives.ReadUInt16BigEndian(maxp.AsSpan(4));
            bool isLong = head[50] != 0 || head[51] != 0;
            // A format that is neither tells itself by the table's length.
            if (head[50] != 0 || head[51] > 1)
                isLong = places.Length >= 4 * (count + 1);
            (tables[SfntTag.Glyf], tables[SfntTag.Loca]) = Order(glyphs, places, isLong, count);
            BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);
        }

        return Write(BinaryPrimitives.ReadUInt32BigEndian(font), tables);
    }

    // Only the glyphs are of use when their end is missing.
    private static SortedDictionary<uint, byte[]> ReadTables(ReadOnlySpan<byte> font)
    {
        var tables = new SortedDictionary<uint, byte[]>();
        int count = BinaryPrimitives.ReadUInt16BigEndian(font[4..]);
        long copied = 0;
        for (int i = 0; i < count && HeaderBytes + ((i + 1) * RecordBytes) <= font.Length; i++)
        {
            ReadOnlySpan<byte> record = font.Slice(HeaderBytes + (i * RecordBytes), RecordBytes);
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(record),
                offset = BinaryPrimitives.ReadUInt32BigEndian(record[8..]),
                length = BinaryPrimitives.ReadUInt32BigEndian(record[12..]);
            if (offset >= font.Length || tables.ContainsKey(tag))
                continue;
            if (length > font.Length - offset)
            {
                if (tag != SfntTag.Glyf)
                    continue;
                length = (uint)(font.Length - offset);
            }

            // Tables may lie on each other, but no font needs more than its bytes twice.
            copied += length;
            if (copied > 2L * font.Length)
                break;
            tables[tag] = font.Slice((int)offset, (int)length).ToArray();
        }

        return tables;
    }

    // Lays the glyphs one after the other. One whose place is missing is empty; every other ends where
    // the next one in the table begins.
    private static (byte[] Glyphs, byte[] Places) Order(byte[] glyphs, ReadOnlySpan<byte> places, bool isLong, int count)
    {
        int size = isLong ? 4 : 2,
            held = places.Length / size;
        var starts = new long[count + 1];
        for (int i = 0; i <= count; i++)
        {
            starts[i] =
                i >= held ? glyphs.Length
                : isLong ? BinaryPrimitives.ReadUInt32BigEndian(places[(i * size)..])
                : 2L * BinaryPrimitives.ReadUInt16BigEndian(places[(i * size)..]);
        }

        long[] sorted = [.. starts, glyphs.Length];
        Array.Sort(sorted);
        // Glyphs may share their bytes, but no font needs more than all of them twice.
        var ordered = new MemoryStream(glyphs.Length);
        byte[] written = new byte[4 * (count + 1)];
        for (int i = 0; i < count; i++)
        {
            long start = starts[i],
                end = Math.Min(starts[i + 1], glyphs.Length);
            if (end != start && start < glyphs.Length)
                end = GetNext(sorted, start);
            if (start < end && ordered.Length + end - start <= 2L * glyphs.Length)
            {
                ordered.Write(glyphs, (int)start, (int)(end - start));
                while (ordered.Length % 4 != 0)
                    ordered.WriteByte(0);
            }

            BinaryPrimitives.WriteUInt32BigEndian(written.AsSpan(4 * (i + 1)), (uint)ordered.Length);
        }

        return (ordered.ToArray(), written);
    }

    private static long GetNext(long[] sorted, long start)
    {
        int at = Array.BinarySearch(sorted, start);
        while (sorted[at] == start)
            at++;
        return sorted[at];
    }

    private static byte[] Write(uint signature, SortedDictionary<uint, byte[]> tables)
    {
        int at = HeaderBytes + (tables.Count * RecordBytes);
        byte[] font = new byte[at + tables.Values.Sum(table => (table.Length + 3) & ~3)];
        BinaryPrimitives.WriteUInt32BigEndian(font, signature);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(4), (ushort)tables.Count);
        int record = HeaderBytes;
        foreach ((uint tag, byte[] table) in tables)
        {
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record), tag);
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 8), (uint)at);
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 12), (uint)table.Length);
            table.CopyTo(font, at);
            record += RecordBytes;
            at += (table.Length + 3) & ~3;
        }

        return font;
    }
}
