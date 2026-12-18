// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-kern-table.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Shaping.OpenType;

// The legacy kern table (shaping plan D10): OpenType version 0 and Apple version 1, formats 0 (pairs), 2 (class
// matrix) and 3 (compact classes). Format 1 subtables (a state machine) and cross-stream subtables are skipped with a
// warning, so the font shapes as if they were absent; Apple variation subtables are skipped as HarfBuzz skips them.
// The table is checked once when the font is read; a table that fails is dropped with a warning, as HarfBuzz's
// sanitizer drops it. Also ported here: KerxTable and KerxSubTableFormat0 and 2 (hb-aat-layout-kerx-table.hh),
// hb_kern_machine_t (hb-kern.hh) and ClassTable (hb-aat-layout-common.hh).
internal sealed class KernTable
{
    private const int StateMachine = 1;

    // LookupFlag::IgnoreMarks.
    private const int IgnoreMarks = 0x0008;

    private readonly TableReader _table;
    private readonly Subtable[] _subtables;
    private readonly int _glyphCount;

    private KernTable(TableReader table, Subtable[] subtables, bool hasData, int glyphCount)
    {
        _table = table;
        _subtables = subtables;
        HasData = hasData;
        _glyphCount = glyphCount;
    }

    public static KernTable Empty { get; } = new(default, [], false, 0);

    // kern::has_data: the first 32 bits are not zero (an OpenType table's version 0 with its subtable count, or an
    // Apple table's version).
    public bool HasData { get; }

    public static KernTable Load(
        ReadOnlyMemory<byte> data,
        int glyphCount,
        List<ShapingWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        if (data.IsEmpty)
        {
            return Empty;
        }

        var table = new TableReader(data, "kern");
        try
        {
            return Read(table, glyphCount, warnings, cancellationToken)
                ?? Drop(warnings, "The kern table is damaged and was left out.");
        }
        catch (MalformedFileException)
        {
            return Drop(warnings, "The kern table is damaged and was left out.");
        }
    }

    // KerxTable::apply through hb_ot_layout_kern: each subtable of the run's direction kerns the run in visual order,
    // the buffer reversed for a backward direction and back again at the end.
    public void Apply(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        buffer.UnsafeToConcat();
        bool horizontal = Directions.IsHorizontal(buffer.Direction);
        bool reverse = Directions.IsBackward(buffer.Direction);
        bool reversed = false;
        foreach (Subtable subtable in _subtables)
        {
            buffer.ConsumeOperations(1);
            buffer.CancellationToken.ThrowIfCancellationRequested();
            if (subtable.Horizontal != horizontal)
            {
                continue;
            }

            // Each subtable walks the run, where HarfBuzz skips one whose glyphs the run cannot hold.
            buffer.ConsumeOperations(buffer.Len);

            if (reverse != reversed)
            {
                buffer.Reverse();
                reversed = reverse;
            }

            if (plan.RequestedKerning)
            {
                Kern(subtable, font, buffer, plan.KernMask);
            }
        }

        if (reversed)
        {
            buffer.Reverse();
        }
    }

    private static KernTable Drop(List<ShapingWarning> warnings, string reason)
    {
        warnings.Add(new ShapingWarning("kern", reason));
        return Empty;
    }

    // kern::sanitize and KerxTable::sanitize: the version and count, then each subtable's header, its length within
    // the table (the last subtable's length is ignored for its format's checks, for fonts whose subtables pass 64 KB)
    // and its format.
    private static KernTable? Read(
        TableReader table,
        int glyphCount,
        List<ShapingWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        if (table.Length < 4)
        {
            return null;
        }

        int major = table.UInt16(0);
        bool apple;
        long count;
        int position;
        int headerSize;
        switch (major)
        {
            case 0:
                apple = false;
                count = table.UInt16(2);
                position = 4;
                headerSize = 6;
                break;
            case 1:
                if (table.Length < 8)
                {
                    return null;
                }

                apple = true;
                count = table.UInt32(4);
                position = 8;
                headerSize = 8;
                break;
            default:
                // Another version applies nothing, as HarfBuzz's dispatch.
                return new KernTable(table, [], table.UInt32(0) != 0, glyphCount);
        }

        var subtables = new List<Subtable>();
        bool skippedMachine = false;
        bool skippedCrossStream = false;
        for (long i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (position > table.Length - headerSize)
            {
                return null;
            }

            long length = apple ? table.UInt32(position) : table.UInt16(position + 2);
            if (length < headerSize || length > table.Length - position)
            {
                return null;
            }

            int coverage = table.UInt8(position + (apple ? 4 : 5));
            int format = table.UInt8(position + (apple ? 5 : 4));
            int end = i < count - 1 ? position + (int)length : table.Length;
            var subtable = new Subtable(
                position,
                position + headerSize,
                end,
                format,
                apple ? (coverage & 0x80) == 0 : (coverage & 0x01) != 0
            );
            if (!Check(table, subtable))
            {
                return null;
            }

            bool crossStream = (coverage & (apple ? 0x40 : 0x04)) != 0;
            bool variation = apple && (coverage & 0x20) != 0;
            if (format == StateMachine)
            {
                skippedMachine = true;
            }
            else if (crossStream)
            {
                skippedCrossStream = true;
            }
            else if (!variation && format is 0 or 2 or 3)
            {
                subtables.Add(subtable);
            }

            position += (int)length;
        }

        if (skippedMachine)
        {
            warnings.Add(new ShapingWarning("kern", "The kern table's state machine subtables (format 1) were skipped."));
        }

        if (skippedCrossStream)
        {
            warnings.Add(new ShapingWarning("kern", "The kern table's cross-stream subtables were skipped."));
        }

        return new KernTable(table, [.. subtables], table.UInt32(0) != 0, glyphCount);
    }

    // Each format's sanitize within the subtable's range. A format 1 subtable is not read (D10), nor is an unknown
    // format, which HarfBuzz accepts.
    private static bool Check(TableReader table, Subtable subtable)
    {
        int start = subtable.Start;
        int body = subtable.Body;
        int end = subtable.End;
        switch (subtable.Format)
        {
            case 0:
            {
                // BinSearchArrayOf<KernPair>: four 16-bit header fields, then six bytes a pair.
                if (body + 8 > end)
                {
                    return false;
                }

                return body + 8 + (6L * table.UInt16(body)) <= end;
            }
            case 2:
            {
                if (body + 8 > end)
                {
                    return false;
                }

                return CheckClassTable(table, start + table.UInt16(body + 2), end)
                    && CheckClassTable(table, start + table.UInt16(body + 4), end)
                    && start + table.UInt16(body + 6) <= end;
            }
            case 3:
            {
                if (body + 6 > end)
                {
                    return false;
                }

                long size =
                    (2L * table.UInt8(body + 2))
                    + (2L * table.UInt16(body))
                    + ((long)table.UInt8(body + 3) * table.UInt8(body + 4));
                return body + 6 + size <= end;
            }
            default:
                return true;
        }
    }

    // ClassTable<HBUINT16>::sanitize.
    private static bool CheckClassTable(TableReader table, int position, int end) =>
        position + 4 <= end && position + 4 + (2L * table.UInt16(position + 2)) <= end;

    // hb_kern_machine_t::kern: each pair of glyphs next to each other, marks skipped, shares its kerning between the
    // first glyph's advance and the second's advance and offset.
    private void Kern(Subtable subtable, ShapingFont font, ShapingBuffer buffer, uint kernMask)
    {
        buffer.UnsafeToConcat();
        var c = new ApplyContext(1, font, buffer, LayoutTable.Empty, static (_, _) => false);
        c.SetLookupMask(kernMask);
        c.SetLookupProps(IgnoreMarks);
        SkippingIterator iterator = c.IterInput;
        bool horizontal = Directions.IsHorizontal(buffer.Direction);
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        int count = buffer.Len;
        int steps = 0;
        for (int idx = 0; idx < count; )
        {
            if ((++steps & 1023) == 0)
            {
                buffer.CancellationToken.ThrowIfCancellationRequested();
            }

            if ((info[idx].Mask & kernMask) == 0)
            {
                idx++;
                continue;
            }

            iterator.ResetFast(idx);
            if (!iterator.Next(out _))
            {
                idx++;
                continue;
            }

            int i = idx;
            int j = iterator.Idx;
            int kern = GetKerning(subtable, info[i].Codepoint, info[j].Codepoint);
            if (kern != 0)
            {
                int kern1 = kern >> 1;
                int kern2 = kern - kern1;
                if (horizontal)
                {
                    pos[i].XAdvance += kern1;
                    pos[j].XAdvance += kern2;
                    pos[j].XOffset += kern2;
                }
                else
                {
                    pos[i].YAdvance += kern1;
                    pos[j].YAdvance += kern2;
                    pos[j].YOffset += kern2;
                }

                buffer.UnsafeToBreak(i, j + 1);
            }

            idx = iterator.Idx;
        }
    }

    private int GetKerning(Subtable subtable, int left, int right) =>
        subtable.Format switch
        {
            0 => PairKerning(subtable, left, right),
            2 => ClassKerning(subtable, left, right),
            _ => CompactKerning(subtable, left, right),
        };

    // KerxSubTableFormat0::get_kerning: a binary search over the pairs, sorted by left then right glyph.
    private int PairKerning(Subtable subtable, int left, int right)
    {
        int pairs = subtable.Body + 8;
        int low = 0;
        int high = _table.UInt16(subtable.Body) - 1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            int pair = pairs + (6 * middle);
            int compare = _table.UInt16(pair) - left;
            if (compare == 0)
            {
                compare = _table.UInt16(pair + 2) - right;
            }

            if (compare == 0)
            {
                return _table.Int16(pair + 4);
            }

            if (compare > 0)
            {
                high = middle - 1;
            }
            else
            {
                low = middle + 1;
            }
        }

        return 0;
    }

    // KerxSubTableFormat2::get_kerning: the class values are byte offsets, a row's from the subtable's start and a
    // column's within the row; only glyphs the class tables list (a class other than CLASS_OUT_OF_BOUNDS, 1) kern, and a
    // value outside the subtable's range reads as 0 (ObsoleteTypes::offsetToIndex and the apply-time sanitize).
    private int ClassKerning(Subtable subtable, int left, int right)
    {
        int leftTable = subtable.Start + _table.UInt16(subtable.Body + 2);
        int rightTable = subtable.Start + _table.UInt16(subtable.Body + 4);
        if (!TryGetClass(leftTable, left, out int l) || !TryGetClass(rightTable, right, out int r))
        {
            return 0;
        }

        int array = _table.UInt16(subtable.Body + 6);
        long offset = (long)l + r;
        if (offset < array)
        {
            return 0;
        }

        long value = subtable.Start + array + (2 * ((offset - array) / 2));
        return value + 2 <= subtable.End ? _table.Int16((int)value) : 0;
    }

    private bool TryGetClass(int classTable, int glyph, out int value)
    {
        int index = glyph - _table.UInt16(classTable);
        if (index < 0 || index >= _table.UInt16(classTable + 2))
        {
            value = 0;
            return false;
        }

        value = _table.UInt16(classTable + 4 + (2 * index));
        return value != 1;
    }

    // KernSubTableFormat3::get_kerning: glyph classes of a byte each index a matrix of value indices; a glyph past the
    // class arrays has class 0, and the font's glyphs past its glyph count do not kern.
    private int CompactKerning(Subtable subtable, int left, int right)
    {
        int body = subtable.Body;
        int glyphs = _table.UInt16(body);
        if (glyphs == 0 || left >= _glyphCount || right >= _glyphCount)
        {
            return 0;
        }

        int valueCount = _table.UInt8(body + 2);
        int leftCount = _table.UInt8(body + 3);
        int rightCount = _table.UInt8(body + 4);
        int values = body + 6;
        int leftClasses = values + (2 * valueCount);
        int rightClasses = leftClasses + glyphs;
        int indices = rightClasses + glyphs;
        int leftClass = left < glyphs ? _table.UInt8(leftClasses + left) : 0;
        int rightClass = right < glyphs ? _table.UInt8(rightClasses + right) : 0;
        if (leftClass >= leftCount || rightClass >= rightCount)
        {
            return 0;
        }

        int index = _table.UInt8(indices + (leftClass * rightCount) + rightClass);
        return index < valueCount ? _table.Int16(values + (2 * index)) : 0;
    }

    // Start is the subtable's header, Body what follows it, End the end of its checked range.
    private readonly record struct Subtable(int Start, int Body, int End, int Format, bool Horizontal);
}
