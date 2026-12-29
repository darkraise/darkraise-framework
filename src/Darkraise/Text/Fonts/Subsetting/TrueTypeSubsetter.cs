// Origin: https://github.com/typst/subsetter
// Version: subsetter 0.2.6, ported to C#; what differs is in the README of Darkraise.Text.Fonts.
// Licence: MIT or Apache-2.0, taken under MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Text.Fonts.Sfnt;
using Darkraise.Text.Fonts.TrueType;

namespace Darkraise.Text.Fonts.Subsetting;

// At the font's default the glyphs keep their bytes and instructions; elsewhere they are written from their outlines.
internal static class TrueTypeSubsetter
{
    private const int GlyphHeaderBytes = 10;
    private const int ArgumentsAreWords = 0x0001;
    private const int HasScale = 0x0008;
    private const int HasMoreComponents = 0x0020;
    private const int HasXAndYScale = 0x0040;
    private const int HasTwoByTwo = 0x0080;

    private const uint ControlValues = 0x63767420; // "cvt "
    private const uint FontProgram = 0x6670676D; // fpgm
    private const uint ControlValueProgram = 0x70726570; // prep

    private const int DirectoryHeaderBytes = 12;
    private const int RecordBytes = 16;
    private const uint Whole = 0xB1B0AFBA;

    public static byte[] Subset(FontInstance font, GlyphSet set, MetricWork work)
    {
        SfntFace face = font.Face.Sfnt;
        bool isVaried = font.Location.ContainsAnyExcept(0f);
        byte[] limits = Table(face, SfntTag.Maxp, 32);
        BinaryPrimitives.WriteUInt32BigEndian(limits, 0x00010000);
        var tables = new SortedDictionary<uint, byte[]>();
        var glyphs = new SubsetWriter();
        var ends = new List<int>();
        if (isVaried)
        {
            WriteOutlines(font, set, glyphs, ends, limits, work);
        }
        else
        {
            CopyGlyphs(face.TrueType!, face.GlyphCount, set, glyphs, ends, work);
            foreach (uint tag in (ReadOnlySpan<uint>)[ControlValues, FontProgram, ControlValueProgram])
            {
                if (face.TryGetTable(tag, out ReadOnlyMemory<byte> program))
                    tables.Add(tag, program.ToArray());
            }
        }

        int count = set.Glyphs.Count;
        BinaryPrimitives.WriteUInt16BigEndian(limits.AsSpan(4), (ushort)count);
        bool isLong = glyphs.Length > 2 * ushort.MaxValue;
        var places = new SubsetWriter();
        foreach (int end in ends.Prepend(0))
        {
            if (isLong)
                places.WriteUInt32((uint)end);
            else
                places.WriteUInt16(end / 2);
        }

        byte[] head = Table(face, SfntTag.Head, 54);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(50), (ushort)(isLong ? 1 : 0));
        byte[] header = Table(face, SfntTag.Hhea, 36);
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x00010000);
        tables.Add(SfntTag.Hmtx, Metrics(font, face, set, glyphs.Written, ends, isVaried, header, work));
        tables.Add(SfntTag.Hhea, header);
        tables.Add(SfntTag.Head, head);
        tables.Add(SfntTag.Maxp, limits);
        tables.Add(SfntTag.Loca, places.ToArray());
        tables.Add(SfntTag.Glyf, glyphs.ToArray());
        // The strings about the font's makers and licence stay in it.
        if (Names(face) is { } names)
            tables.Add(SfntTag.Name, names);
        if (face.TryGetTable(SfntTag.Post, out _))
        {
            byte[] description = Table(face, SfntTag.Post, 32);
            BinaryPrimitives.WriteUInt32BigEndian(description, 0x00030000);
            tables.Add(SfntTag.Post, description);
        }

        return Assemble(tables);
    }

    // The start of a table, with zeros for what it lacks.
    private static byte[] Table(SfntFace face, uint tag, int length)
    {
        byte[] start = new byte[length];
        if (face.TryGetTable(tag, out ReadOnlyMemory<byte> table))
            table.Span[..Math.Min(length, table.Length)].CopyTo(start);
        return start;
    }

    // Adds the parts of composite glyphs to the set while it goes through it.
    private static void CopyGlyphs(
        TrueTypeGlyphs source,
        int sourceCount,
        GlyphSet set,
        SubsetWriter glyphs,
        List<int> ends,
        MetricWork work
    )
    {
        for (int i = 0; i < set.Glyphs.Count; i++)
        {
            work.Charge(1);
            ushort glyphId = set.Glyphs[i];
            int start = glyphs.Length;
            ReadOnlySpan<byte> data = source.GetData(glyphId).Span;
            glyphs.Write(data);
            if (data.Length >= 2 && BinaryPrimitives.ReadInt16BigEndian(data) < 0)
            {
                byte[] composite = data.ToArray();
                try
                {
                    Renumber(composite, sourceCount, set);
                }
                catch (MalformedFileException e)
                {
                    throw GlyphWork.Damaged(glyphId, e);
                }

                glyphs.Truncate(start);
                glyphs.Write(composite);
            }

            glyphs.Align(2);
            ends.Add(glyphs.Length);
        }
    }

    private static void Renumber(byte[] composite, int sourceCount, GlyphSet set)
    {
        var reader = new FontReader(composite, "composite glyph");
        reader.Skip(GlyphHeaderBytes);
        int flags;
        do
        {
            flags = reader.ReadUInt16();
            int place = reader.Position;
            ushort part = reader.ReadUInt16();
            if (part >= sourceCount)
                throw new MalformedFileException($"A component names glyph {part} of {sourceCount}.");
            BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(place), set.Add(part));
            reader.Skip((flags & ArgumentsAreWords) != 0 ? 4 : 2);
            reader.Skip(
                (flags & HasScale) != 0 ? 2
                : (flags & HasXAndYScale) != 0 ? 4
                : (flags & HasTwoByTwo) != 0 ? 8
                : 0
            );
        } while ((flags & HasMoreComponents) != 0);
    }

    private static void WriteOutlines(
        FontInstance font,
        GlyphSet set,
        SubsetWriter glyphs,
        List<int> ends,
        byte[] limits,
        MetricWork work
    )
    {
        int points = 0,
            contours = 0;
        foreach (ushort glyphId in set.Glyphs)
        {
            var outline = new TrueTypeOutlineWriter();
            font.GetOutline(glyphId, outline, work);
            outline.Write(glyphs);
            glyphs.Align(2);
            ends.Add(glyphs.Length);
            points = Math.Max(points, outline.PointCount);
            contours = Math.Max(contours, outline.ContourCount);
        }

        // Nothing is composed or has instructions any more.
        limits.AsSpan(6).Clear();
        BinaryPrimitives.WriteUInt16BigEndian(limits.AsSpan(6), (ushort)points);
        BinaryPrimitives.WriteUInt16BigEndian(limits.AsSpan(8), (ushort)contours);
        BinaryPrimitives.WriteUInt16BigEndian(limits.AsSpan(14), 1);
    }

    // The advances at the end that are alike are written once, and the header says where they start.
    private static byte[] Metrics(
        FontInstance font,
        SfntFace face,
        GlyphSet set,
        ReadOnlySpan<byte> outlines,
        List<int> ends,
        bool isVaried,
        byte[] header,
        MetricWork work
    )
    {
        IReadOnlyList<ushort> glyphs = set.Glyphs;
        int[] advances = [.. glyphs.Select(glyph => Math.Clamp(Round(font.GetAdvanceWidth(glyph, work)), 0, ushort.MaxValue))];
        int full = advances.Length;
        while (full > 1 && advances[full - 2] == advances[^1])
            full--;
        int pairs = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(34)),
            held = face.HasHorizontalMetrics && face.TryGetTable(SfntTag.Hmtx, out ReadOnlyMemory<byte> table) ? table.Length : 0;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(34), (ushort)full);
        var metrics = new SubsetWriter();
        for (int i = 0; i < advances.Length; i++)
        {
            if (i < full)
                metrics.WriteUInt16(advances[i]);
            int start = i == 0 ? 0 : ends[i - 1];
            // A glyph written from its outline is drawn where it is written, and so is one whose side bearing the font lacks.
            bool hasBearing = !isVaried && 2L * (Math.Min(pairs, glyphs[i] + 1) + glyphs[i] + 1) <= held;
            metrics.WriteUInt16(
                hasBearing ? Round(font.GetLeftSideBearing(glyphs[i]))
                : ends[i] - start >= GlyphHeaderBytes ? BinaryPrimitives.ReadInt16BigEndian(outlines[(start + 2)..])
                : 0
            );
        }

        return metrics.ToArray();
    }

    private static int Round(float value) => (int)MathF.Round(value, MidpointRounding.AwayFromZero);

    private static byte[]? Names(SfntFace face)
    {
        const int FirstNameId = 0,
            LastNameId = 14;
        if (!face.TryGetTable(SfntTag.Name, out ReadOnlyMemory<byte> data))
            return null;
        NameTable source;
        try
        {
            source = NameTable.Parse(data);
        }
        catch (MalformedFileException)
        {
            return null;
        }

        var records = new SubsetWriter();
        var storage = new SubsetWriter();
        var places = new Dictionary<(int Offset, int Length), int>();
        int count = 0;
        for (int i = 0; i < source.Count; i++)
        {
            NameRecord record = source.GetRecord(i);
            if (record.NameId is < FirstNameId or > LastNameId || !NameTable.IsUnicode(record))
                continue;
            if (!places.TryGetValue((record.Offset, record.Length), out int place))
            {
                ReadOnlySpan<byte> text = source.GetBytes(record);
                if (text.IsEmpty || storage.Length + text.Length > ushort.MaxValue)
                    continue;
                place = storage.Length;
                places.Add((record.Offset, record.Length), place);
                storage.Write(text);
            }

            records.WriteUInt16(record.Platform);
            records.WriteUInt16(record.Encoding);
            records.WriteUInt16(record.Language);
            records.WriteUInt16(record.NameId);
            records.WriteUInt16(record.Length);
            records.WriteUInt16(place);
            count++;
        }

        var names = new SubsetWriter();
        names.WriteUInt16(0);
        names.WriteUInt16(count);
        // The place of the strings has two bytes.
        int strings = 6 + records.Length;
        if (count == 0 || strings > ushort.MaxValue)
            return null;
        names.WriteUInt16(strings);
        names.Write(records.Written);
        names.Write(storage.Written);
        return names.ToArray();
    }

    private static byte[] Assemble(SortedDictionary<uint, byte[]> tables)
    {
        var file = new SubsetWriter();
        int power = 1 << (31 - int.LeadingZeroCount(tables.Count));
        file.WriteUInt32(SfntTag.TrueType);
        file.WriteUInt16(tables.Count);
        file.WriteUInt16(power * RecordBytes);
        file.WriteUInt16(31 - int.LeadingZeroCount(power));
        file.WriteUInt16((tables.Count - power) * RecordBytes);
        int offset = DirectoryHeaderBytes + (tables.Count * RecordBytes),
            head = 0;
        foreach ((uint tag, byte[] data) in tables)
        {
            if (tag == SfntTag.Head)
                head = offset;
            file.WriteUInt32(tag);
            file.WriteUInt32(Sum(data));
            file.WriteUInt32((uint)offset);
            file.WriteUInt32((uint)data.Length);
            offset += (data.Length + 3) & ~3;
        }

        foreach (byte[] data in tables.Values)
        {
            file.Write(data);
            file.Align(4);
        }

        byte[] font = file.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(head + 8), Whole - Sum(font));
        return font;
    }

    private static uint Sum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (; data.Length >= 4; data = data[4..])
            sum += BinaryPrimitives.ReadUInt32BigEndian(data);
        Span<byte> last = stackalloc byte[4];
        last.Clear();
        data.CopyTo(last);
        return sum + BinaryPrimitives.ReadUInt32BigEndian(last);
    }
}
