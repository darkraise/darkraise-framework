// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/OT/Layout/GPOS/GPOS.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Text.Shaping.OpenType;

// Every GPOS lookup type (the files of OT/Layout/GPOS): single, pair, cursive, mark-to-base, mark-to-ligature,
// mark-to-mark, context, chained context and extension positioning. Positions are absolute in the table; 0 is a Null
// subtable, which applies nowhere.
//
// HarfBuzz rounds anchor arithmetic (roundf) to its integer scale. Positions here are font units, which are whole for a
// static font, so rounding changes nothing there, and shaping plan D6 leaves positions unrounded under variations.
// Device tables need a ppem (none here, D8) or variation coordinates: away from a variable font's default their
// VariationIndex tables add GDEF's deltas, and otherwise HarfBuzz reads past them too.
internal static class PositioningLookups
{
    public const int Single = 1;
    public const int Pair = 2;
    public const int Cursive = 3;
    public const int MarkBase = 4;
    public const int MarkLigature = 5;
    public const int MarkMark = 6;
    public const int Context = 7;
    public const int ChainContext = 8;
    public const int Extension = 9;

    // LookupFlag::IgnoreMarks.
    private const int IgnoreMarks = 0x0008;

    // hb_ot_layout_lookup_accelerator_t::apply: the first subtable that applies at the current glyph.
    public static bool ApplyLookup(ApplyContext c, int lookup)
    {
        LayoutTable gpos = c.Layout;
        int type = gpos.GetLookupType(lookup);
        int count = gpos.GetSubtableCount(lookup);
        // The first subtable is paid for by the glyph's step of the lookup's walk, or by the nested lookup's operation.
        c.Buffer.ConsumeOperations(Math.Max(0, count - 1));
        for (int i = 0; i < count; i++)
        {
            if (Apply(c, type, gpos.GetSubtableOffset(lookup, i)))
            {
                return true;
            }
        }

        return false;
    }

    // PosLookup::dispatch_recurse_func: a nested lookup applies at the current glyph with its own flags and match
    // positions, whatever its mask.
    public static bool Recurse(ApplyContext c, int lookupIndex)
    {
        LayoutTable gpos = c.Layout;
        int lookup = gpos.LookupOffset(lookupIndex);
        int savedProps = c.LookupProps;
        int savedIndex = c.LookupIndex;
        c.LookupIndex = lookupIndex;
        c.SetLookupProps(gpos.GetLookupProps(lookup));
        int[] savedPositions = c.SwapInMatchPositions();
        try
        {
            return lookupIndex < gpos.LookupCount && ApplyLookup(c, lookup);
        }
        finally
        {
            c.RestoreMatchPositions(savedPositions);
            c.LookupIndex = savedIndex;
            c.SetLookupProps(savedProps);
        }
    }

    // PosLookupSubTable::dispatch for apply.
    public static bool Apply(ApplyContext c, int type, int subtable)
    {
        if (subtable == 0)
        {
            return false;
        }

        TableReader table = c.Table;
        switch (type)
        {
            case Single:
                return ApplySingle(c, table, subtable);
            case Pair:
                return table.UInt16(subtable) switch
                {
                    1 => ApplyPairFormat1(c, table, subtable),
                    2 => ApplyPairFormat2(c, table, subtable),
                    _ => false,
                };
            case Cursive:
                return table.UInt16(subtable) == 1 && ApplyCursive(c, table, subtable);
            case MarkBase:
                return table.UInt16(subtable) == 1 && ApplyMarkBase(c, table, subtable);
            case MarkLigature:
                return table.UInt16(subtable) == 1 && ApplyMarkLigature(c, table, subtable);
            case MarkMark:
                return table.UInt16(subtable) == 1 && ApplyMarkMark(c, table, subtable);
            case Context:
                return ContextLookups.ApplyContext(c, subtable);
            case ChainContext:
                return ContextLookups.ApplyChainContext(c, subtable);
            case Extension:
            {
                if (table.UInt16(subtable) != 1)
                {
                    return false;
                }

                long target = subtable + (long)table.UInt32(subtable + 4);
                return target != subtable && target <= int.MaxValue && Apply(c, table.UInt16(subtable + 2), (int)target);
            }
            default:
                return false;
        }
    }

    private static int CoverageIndex(TableReader table, int subtable, int field, int glyph) =>
        new Coverage(table, ContextLookups.OffsetFrom(table, subtable, field)).GetIndex(glyph);

    // SinglePosFormat1 and SinglePosFormat2.
    private static bool ApplySingle(ApplyContext c, TableReader table, int subtable)
    {
        ShapingBuffer buffer = c.Buffer;
        int format = table.UInt16(subtable);
        if (format is not (1 or 2))
        {
            return false;
        }

        int index = CoverageIndex(table, subtable, subtable + 2, buffer.Cur().Codepoint);
        if (index == Coverage.NotCovered)
        {
            return false;
        }

        int valueFormat = table.UInt16(subtable + 4);
        int values;
        if (format == 1)
        {
            values = subtable + 6;
        }
        else
        {
            if (index >= table.UInt16(subtable + 6))
            {
                return false;
            }

            values = subtable + 8 + (2 * index * ValueLength(valueFormat));
        }

        ApplyValue(c, table, subtable, valueFormat, values, ref buffer.CurPos());
        buffer.Idx++;
        return true;
    }

    // PairPosFormat1_3<SmallTypes>::apply and PairSet::apply: the second glyph found by binary search in the pair set.
    private static bool ApplyPairFormat1(ApplyContext c, TableReader table, int subtable)
    {
        ShapingBuffer buffer = c.Buffer;
        int index = CoverageIndex(table, subtable, subtable + 2, buffer.Cur().Codepoint);
        if (index == Coverage.NotCovered)
        {
            return false;
        }

        SkippingIterator iterator = c.IterInput;
        iterator.ResetFast(buffer.Idx);
        if (!iterator.Next(out int unsafeTo))
        {
            buffer.UnsafeToConcat(buffer.Idx, unsafeTo);
            return false;
        }

        int pos = iterator.Idx;
        int pairSet = ContextLookups.OffsetArrayItem(table, subtable, subtable + 8, index);
        int valueFormat1 = table.UInt16(subtable + 4);
        int valueFormat2 = table.UInt16(subtable + 6);
        int len1 = ValueLength(valueFormat1);
        int len2 = ValueLength(valueFormat2);
        int recordSize = 2 + (2 * (len1 + len2));
        int count = pairSet == 0 ? 0 : table.UInt16(pairSet);
        int second = buffer.Info[pos].Codepoint;

        int low = 0;
        int high = count - 1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            int record = pairSet + 2 + (middle * recordSize);
            int glyph = table.UInt16(record);
            if (second < glyph)
            {
                high = middle - 1;
            }
            else if (second > glyph)
            {
                low = middle + 1;
            }
            else
            {
                bool appliedFirst = len1 != 0 && ApplyValue(c, table, pairSet, valueFormat1, record + 2, ref buffer.CurPos());
                bool appliedSecond =
                    len2 != 0 && ApplyValue(c, table, pairSet, valueFormat2, record + 2 + (2 * len1), ref buffer.Pos[pos]);
                if (appliedFirst || appliedSecond)
                {
                    buffer.UnsafeToBreak(buffer.Idx, pos + 1);
                }

                if (len2 != 0)
                {
                    pos++;

                    // https://github.com/harfbuzz/harfbuzz/issues/3824
                    // https://github.com/harfbuzz/harfbuzz/issues/3888#issuecomment-1326781116
                    buffer.UnsafeToBreak(buffer.Idx, pos + 1);
                }

                buffer.Idx = pos;
                return true;
            }
        }

        buffer.UnsafeToConcat(buffer.Idx, pos + 1);
        return false;
    }

    // PairPosFormat2_4<SmallTypes>::apply: the two glyphs' classes index a matrix of value pairs. HarfBuzz's
    // HB_SPLIT_KERN branch is compiled out and is not ported.
    private static bool ApplyPairFormat2(ApplyContext c, TableReader table, int subtable)
    {
        ShapingBuffer buffer = c.Buffer;
        int index = CoverageIndex(table, subtable, subtable + 2, buffer.Cur().Codepoint);
        if (index == Coverage.NotCovered)
        {
            return false;
        }

        SkippingIterator iterator = c.IterInput;
        iterator.ResetFast(buffer.Idx);
        if (!iterator.Next(out int unsafeTo))
        {
            buffer.UnsafeToConcat(buffer.Idx, unsafeTo);
            return false;
        }

        int class1 = new ClassDefinition(table, ContextLookups.OffsetFrom(table, subtable, subtable + 8)).GetClass(
            buffer.Cur().Codepoint
        );
        int class2 = new ClassDefinition(table, ContextLookups.OffsetFrom(table, subtable, subtable + 10)).GetClass(
            buffer.Info[iterator.Idx].Codepoint
        );
        int class1Count = table.UInt16(subtable + 12);
        int class2Count = table.UInt16(subtable + 14);
        if (class1 >= class1Count || class2 >= class2Count)
        {
            buffer.UnsafeToConcat(buffer.Idx, iterator.Idx + 1);
            return false;
        }

        int valueFormat1 = table.UInt16(subtable + 4);
        int valueFormat2 = table.UInt16(subtable + 6);
        int len1 = ValueLength(valueFormat1);
        int len2 = ValueLength(valueFormat2);
        int record = subtable + 16 + (2 * (len1 + len2) * ((class1 * class2Count) + class2));

        bool appliedFirst = len1 != 0 && ApplyValue(c, table, subtable, valueFormat1, record, ref buffer.CurPos());
        bool appliedSecond =
            len2 != 0 && ApplyValue(c, table, subtable, valueFormat2, record + (2 * len1), ref buffer.Pos[iterator.Idx]);
        if (appliedFirst || appliedSecond)
        {
            buffer.UnsafeToBreak(buffer.Idx, iterator.Idx + 1);
        }
        else
        {
            buffer.UnsafeToConcat(buffer.Idx, iterator.Idx + 1);
        }

        if (len2 != 0)
        {
            iterator.Idx++;

            // https://github.com/harfbuzz/harfbuzz/issues/3824
            // https://github.com/harfbuzz/harfbuzz/issues/3888#issuecomment-1326781116
            buffer.UnsafeToBreak(buffer.Idx, iterator.Idx + 1);
        }

        buffer.Idx = iterator.Idx;
        return true;
    }

    // CursivePosFormat1::apply: the previous glyph's exit anchor meets this glyph's entry anchor. The entry-exit
    // records' anchors were not checked when the table was read (lazy_some_gpos), so they are checked here.
    private static bool ApplyCursive(ApplyContext c, TableReader table, int subtable)
    {
        ShapingBuffer buffer = c.Buffer;
        int thisEntry = EntryExitAnchor(c, table, subtable, buffer.Cur().Codepoint, exit: false);
        if (thisEntry == 0)
        {
            return false;
        }

        SkippingIterator iterator = c.IterInput;
        iterator.ResetFast(buffer.Idx);
        if (!iterator.Prev(out int unsafeFrom))
        {
            buffer.UnsafeToConcatFromOutbuffer(unsafeFrom, buffer.Idx + 1);
            return false;
        }

        int prevExit = EntryExitAnchor(c, table, subtable, buffer.Info[iterator.Idx].Codepoint, exit: true);
        if (prevExit == 0)
        {
            buffer.UnsafeToConcatFromOutbuffer(iterator.Idx, buffer.Idx + 1);
            return false;
        }

        int i = iterator.Idx;
        int j = buffer.Idx;
        buffer.UnsafeToBreak(i, j + 1);
        (float exitX, float exitY) = GetAnchor(c, table, prevExit);
        (float entryX, float entryY) = GetAnchor(c, table, thisEntry);

        GlyphPosition[] pos = buffer.Pos;
        float d;

        // Main-direction adjustment.
        switch (c.Direction)
        {
            case ShapingDirection.LeftToRight:
                pos[i].XAdvance = exitX + pos[i].XOffset;
                d = entryX + pos[j].XOffset;
                pos[j].XAdvance -= d;
                pos[j].XOffset -= d;
                break;
            case ShapingDirection.RightToLeft:
                d = exitX + pos[i].XOffset;
                pos[i].XAdvance -= d;
                pos[i].XOffset -= d;
                pos[j].XAdvance = entryX + pos[j].XOffset;
                break;
            case ShapingDirection.TopToBottom:
                pos[i].YAdvance = exitY + pos[i].YOffset;
                d = entryY + pos[j].YOffset;
                pos[j].YAdvance -= d;
                pos[j].YOffset -= d;
                break;
            case ShapingDirection.BottomToTop:
                d = exitY + pos[i].YOffset;
                pos[i].YAdvance -= d;
                pos[i].YOffset -= d;
                pos[j].YAdvance = entryY;
                break;
        }

        // Cross-direction adjustment: the child attaches to its parent, as in a rooted tree whose root stays on the
        // baseline. Right-to-left is the common case (Arabic).
        int child = i;
        int parent = j;
        float xOffset = entryX - exitX;
        float yOffset = entryY - exitY;
        if ((c.LookupProps & LayoutTable.RightToLeft) == 0)
        {
            (child, parent) = (parent, child);
            xOffset = -xOffset;
            yOffset = -yOffset;
        }

        // A child already connected to another glyph has its old chain reversed, so that whole tree now hangs from the
        // new parent, which may itself lie on that chain.
        ReverseCursiveMinorOffset(c, pos, buffer.Len, child, parent);

        pos[child].AttachType = AttachType.Cursive;
        pos[child].AttachChain = unchecked((short)(parent - child));
        buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;
        bool horizontal = Directions.IsHorizontal(c.Direction);
        if (horizontal)
        {
            pos[child].YOffset = yOffset;
        }
        else
        {
            pos[child].XOffset = xOffset;
        }

        // A parent attached to its child is separated from it. https://github.com/harfbuzz/harfbuzz/issues/2469
        if (pos[parent].AttachChain == -pos[child].AttachChain)
        {
            pos[parent].AttachChain = 0;
            if (horizontal)
            {
                pos[parent].YOffset = 0;
            }
            else
            {
                pos[parent].XOffset = 0;
            }
        }

        buffer.Idx++;
        return true;
    }

    // The entry or exit anchor of a glyph's EntryExitRecord, 0 when the glyph is not covered, the offset is Null, or the
    // anchor fails the apply-time check.
    private static int EntryExitAnchor(ApplyContext c, TableReader table, int subtable, int glyph, bool exit)
    {
        int index = CoverageIndex(table, subtable, subtable + 2, glyph);
        if (index == Coverage.NotCovered || index >= table.UInt16(subtable + 4))
        {
            return 0;
        }

        int field = subtable + 6 + (4 * index) + (exit ? 2 : 0);
        int offset = table.UInt16(field);
        if (offset == 0 || !c.ApplySanitizer.Offset16(field, subtable, SanitizeAnchor))
        {
            return 0;
        }

        return subtable + offset;
    }

    // reverse_cursive_minor_offset, which HarfBuzz recurses once per chained glyph, as a loop with the same result
    // (shaping plan D7): the chain from i is walked and cut, then each link is turned around from its far end back.
    private static void ReverseCursiveMinorOffset(ApplyContext c, GlyphPosition[] pos, int length, int i, int newParent)
    {
        List<(int From, int To, short Chain, byte Type)> links = c.CursiveLinks;
        links.Clear();
        int current = i;
        while (true)
        {
            short chain = pos[current].AttachChain;
            byte type = pos[current].AttachType;
            if (chain == 0 || (type & AttachType.Cursive) == 0)
            {
                break;
            }

            pos[current].AttachChain = 0;
            int next = current + chain;

            // Stop at the new parent; HarfBuzz trusts the chain to stay in the buffer, which a 16-bit chain over a
            // longer buffer need not.
            if (next == newParent || (uint)next >= (uint)length)
            {
                break;
            }

            links.Add((current, next, chain, type));
            current = next;
        }

        c.Buffer.ConsumeOperations(1 + links.Count);
        bool horizontal = Directions.IsHorizontal(c.Direction);
        for (int k = links.Count - 1; k >= 0; k--)
        {
            (int from, int to, short chain, byte type) = links[k];
            if (horizontal)
            {
                pos[to].YOffset = -pos[from].YOffset;
            }
            else
            {
                pos[to].XOffset = -pos[from].XOffset;
            }

            pos[to].AttachChain = (short)-chain;
            pos[to].AttachType = type;
        }
    }

    // MarkBasePosFormat1_2::accept: a mark attaches only to the first glyph of a MultipleSubst sequence, unless a mark
    // sits inside the sequence. https://github.com/harfbuzz/harfbuzz/issues/740, issues/1020
    private static bool AcceptBase(ShapingBuffer buffer, int idx)
    {
        ref GlyphInfo info = ref buffer.Info[idx];
        if ((info.GlyphProps & GlyphProps.Multiplied) == 0 || LigatureProps.GetLigComp(info) == 0 || idx == 0)
        {
            return true;
        }

        ref GlyphInfo before = ref buffer.Info[idx - 1];
        return UnicodeProps.IsMarkGlyph(before)
            || (before.GlyphProps & GlyphProps.Multiplied) == 0
            || LigatureProps.GetLigId(info) != LigatureProps.GetLigId(before)
            || LigatureProps.GetLigComp(info) != LigatureProps.GetLigComp(before) + 1;
    }

    // MarkBasePosFormat1_2::apply: the base is found by walking back over marks, from the cached last base on, rather
    // than with the iterator's prev, which would be quadratic.
    private static bool ApplyMarkBase(ApplyContext c, TableReader table, int subtable)
    {
        ShapingBuffer buffer = c.Buffer;
        int markIndex = CoverageIndex(table, subtable, subtable + 2, buffer.Cur().Codepoint);
        if (markIndex == Coverage.NotCovered)
        {
            return false;
        }

        var baseCoverage = new Coverage(table, ContextLookups.OffsetFrom(table, subtable, subtable + 4));
        SkippingIterator iterator = c.IterInput;
        iterator.SetLookupProps(IgnoreMarks);
        if (c.LastBaseUntil > buffer.Idx)
        {
            c.LastBaseUntil = 0;
            c.LastBase = -1;
        }

        for (int j = buffer.Idx; j > c.LastBaseUntil; j--)
        {
            int match = iterator.Match(buffer.Info[j - 1]);
            if (match == SkippingIterator.Matched)
            {
                // https://github.com/harfbuzz/harfbuzz/issues/4124
                if (!AcceptBase(buffer, j - 1) && baseCoverage.GetIndex(buffer.Info[j - 1].Codepoint) == Coverage.NotCovered)
                {
                    match = SkippingIterator.Skipped;
                }
            }

            if (match == SkippingIterator.Matched)
            {
                c.LastBase = j - 1;
                break;
            }
        }

        c.LastBaseUntil = buffer.Idx;
        if (c.LastBase == -1)
        {
            buffer.UnsafeToConcatFromOutbuffer(0, buffer.Idx + 1);
            return false;
        }

        int idx = c.LastBase;

        // Checking that the matched glyph is a base glyph by GDEF is too strong, as HarfBuzz finds.
        int baseIndex = baseCoverage.GetIndex(buffer.Info[idx].Codepoint);
        if (baseIndex == Coverage.NotCovered)
        {
            buffer.UnsafeToConcatFromOutbuffer(idx, buffer.Idx + 1);
            return false;
        }

        return ApplyMarkArray(
            c,
            table,
            ContextLookups.OffsetFrom(table, subtable, subtable + 8),
            markIndex,
            baseIndex,
            ContextLookups.OffsetFrom(table, subtable, subtable + 10),
            table.UInt16(subtable + 6),
            idx
        );
    }

    // MarkLigPosFormat1_2::apply: a mark of the same ligature attaches to its own component, any other to the last.
    private static bool ApplyMarkLigature(ApplyContext c, TableReader table, int subtable)
    {
        ShapingBuffer buffer = c.Buffer;
        int markIndex = CoverageIndex(table, subtable, subtable + 2, buffer.Cur().Codepoint);
        if (markIndex == Coverage.NotCovered)
        {
            return false;
        }

        SkippingIterator iterator = c.IterInput;
        iterator.SetLookupProps(IgnoreMarks);
        if (c.LastBaseUntil > buffer.Idx)
        {
            c.LastBaseUntil = 0;
            c.LastBase = -1;
        }

        for (int j = buffer.Idx; j > c.LastBaseUntil; j--)
        {
            if (iterator.Match(buffer.Info[j - 1]) == SkippingIterator.Matched)
            {
                c.LastBase = j - 1;
                break;
            }
        }

        c.LastBaseUntil = buffer.Idx;
        if (c.LastBase == -1)
        {
            buffer.UnsafeToConcatFromOutbuffer(0, buffer.Idx + 1);
            return false;
        }

        int idx = c.LastBase;
        int ligatureIndex = CoverageIndex(table, subtable, subtable + 4, buffer.Info[idx].Codepoint);
        if (ligatureIndex == Coverage.NotCovered)
        {
            buffer.UnsafeToConcatFromOutbuffer(idx, buffer.Idx + 1);
            return false;
        }

        int ligatureArray = ContextLookups.OffsetFrom(table, subtable, subtable + 10);
        int ligatureAttach =
            ligatureArray == 0 ? 0 : ContextLookups.OffsetArrayItem(table, ligatureArray, ligatureArray, ligatureIndex);
        int componentCount = ligatureAttach == 0 ? 0 : table.UInt16(ligatureAttach);
        if (componentCount == 0)
        {
            buffer.UnsafeToConcatFromOutbuffer(idx, buffer.Idx + 1);
            return false;
        }

        // With the found ligature's id, the mark's component number picks the component; otherwise the last one.
        int ligId = LigatureProps.GetLigId(buffer.Info[idx]);
        int markId = LigatureProps.GetLigId(buffer.Cur());
        int markComponent = LigatureProps.GetLigComp(buffer.Cur());
        int componentIndex =
            ligId != 0 && ligId == markId && markComponent > 0 ? Math.Min(componentCount, markComponent) - 1 : componentCount - 1;

        return ApplyMarkArray(
            c,
            table,
            ContextLookups.OffsetFrom(table, subtable, subtable + 8),
            markIndex,
            componentIndex,
            ligatureAttach,
            table.UInt16(subtable + 6),
            idx
        );
    }

    // MarkMarkPosFormat1_2::apply: the previous mark, found under the lookup's mark filtering, of the same base or the
    // same ligature component.
    private static bool ApplyMarkMark(ApplyContext c, TableReader table, int subtable)
    {
        ShapingBuffer buffer = c.Buffer;
        int mark1Index = CoverageIndex(table, subtable, subtable + 2, buffer.Cur().Codepoint);
        if (mark1Index == Coverage.NotCovered)
        {
            return false;
        }

        SkippingIterator iterator = c.IterInput;
        iterator.ResetFast(buffer.Idx);
        iterator.SetLookupProps(c.LookupProps & ~LayoutTable.IgnoreFlags);
        if (!iterator.Prev(out int unsafeFrom))
        {
            buffer.UnsafeToConcatFromOutbuffer(unsafeFrom, buffer.Idx + 1);
            return false;
        }

        if (!UnicodeProps.IsMarkGlyph(buffer.Info[iterator.Idx]))
        {
            buffer.UnsafeToConcatFromOutbuffer(iterator.Idx, buffer.Idx + 1);
            return false;
        }

        int j = iterator.Idx;
        int id1 = LigatureProps.GetLigId(buffer.Cur());
        int id2 = LigatureProps.GetLigId(buffer.Info[j]);
        int comp1 = LigatureProps.GetLigComp(buffer.Cur());
        int comp2 = LigatureProps.GetLigComp(buffer.Info[j]);

        // Marks of the same base, or of the same ligature component; or, when the ids differ, one mark is itself a
        // ligature.
        bool good = id1 == id2 ? id1 == 0 || comp1 == comp2 : (id1 > 0 && comp1 == 0) || (id2 > 0 && comp2 == 0);
        if (!good)
        {
            buffer.UnsafeToConcatFromOutbuffer(iterator.Idx, buffer.Idx + 1);
            return false;
        }

        int mark2Index = CoverageIndex(table, subtable, subtable + 4, buffer.Info[j].Codepoint);
        if (mark2Index == Coverage.NotCovered)
        {
            buffer.UnsafeToConcatFromOutbuffer(iterator.Idx, buffer.Idx + 1);
            return false;
        }

        return ApplyMarkArray(
            c,
            table,
            ContextLookups.OffsetFrom(table, subtable, subtable + 8),
            mark1Index,
            mark2Index,
            ContextLookups.OffsetFrom(table, subtable, subtable + 10),
            table.UInt16(subtable + 6),
            j
        );
    }

    // MarkArray::apply: the mark's anchor meets the glyph's anchor of the mark's class. A subtable without that anchor
    // returns false, so later subtables may have it.
    private static bool ApplyMarkArray(
        ApplyContext c,
        TableReader table,
        int markArray,
        int markIndex,
        int glyphIndex,
        int anchorMatrix,
        int classCount,
        int glyphPos
    )
    {
        ShapingBuffer buffer = c.Buffer;

        // A mark index past the array reads HarfBuzz's Null record: class 0 and a Null anchor.
        int markClass = 0;
        int markAnchor = 0;
        if (markArray != 0 && (uint)markIndex < table.UInt16(markArray))
        {
            int record = markArray + 2 + (4 * markIndex);
            markClass = table.UInt16(record);
            markAnchor = ContextLookups.OffsetFrom(table, markArray, record + 2);
        }

        int glyphAnchor = MatrixAnchor(c, table, anchorMatrix, glyphIndex, markClass, classCount);
        if (glyphAnchor < 0)
        {
            return false;
        }

        buffer.UnsafeToBreak(glyphPos, buffer.Idx + 1);
        (float markX, float markY) = GetAnchor(c, table, markAnchor);
        (float baseX, float baseY) = GetAnchor(c, table, glyphAnchor);

        ref GlyphPosition o = ref buffer.CurPos();
        o.XOffset = baseX - markX;
        o.YOffset = baseY - markY;
        o.AttachType = AttachType.Mark;
        o.AttachChain = unchecked((short)(glyphPos - buffer.Idx));
        buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;

        buffer.Idx++;
        return true;
    }

    // AnchorMatrix::get_anchor: the anchor's position, or -1 when it is not found (out of the matrix, a Null offset, or
    // an anchor that fails the apply-time check, the matrix's offsets having been read past when the table was read).
    private static int MatrixAnchor(ApplyContext c, TableReader table, int matrix, int row, int column, int columns)
    {
        if (matrix == 0 || (uint)row >= table.UInt16(matrix) || (uint)column >= (uint)columns)
        {
            return -1;
        }

        int field = matrix + 2 + (2 * ((row * columns) + column));
        if (!c.ApplySanitizer.Offset16(field, matrix, SanitizeAnchor))
        {
            return -1;
        }

        int offset = table.UInt16(field);
        return offset == 0 ? -1 : matrix + offset;
    }

    // Anchor::get_anchor: formats 1 to 3 give their coordinates (format 2's contour point needs a ppem, D8), and format
    // 3's Device tables add their deltas away from a variable font's default, each checked when used; a Null or unknown
    // anchor gives 0, 0.
    private static (float X, float Y) GetAnchor(ApplyContext c, TableReader table, int anchor)
    {
        int format = anchor == 0 ? 0 : table.UInt16(anchor);
        if (format is not (1 or 2 or 3))
        {
            return (0, 0);
        }

        float x = table.Int16(anchor + 2);
        float y = table.Int16(anchor + 4);
        if (format == 3 && c.Font.Deltas.HasNonzeroCoords)
        {
            x += AnchorDevice(c, table, anchor, anchor + 6);
            y += AnchorDevice(c, table, anchor, anchor + 8);
        }

        return (x, y);
    }

    private static float AnchorDevice(ApplyContext c, TableReader table, int anchor, int field)
    {
        int offset = table.UInt16(field);
        return offset == 0 || !c.ApplySanitizer.Offset16(field, anchor, GlyphDefinitionTable.SanitizeDevice)
            ? 0
            : c.Font.Deltas.GetDeviceDelta(table, anchor + offset, c.Buffer);
    }

    // The number of 16-bit values a ValueRecord of the format holds.
    public static int ValueLength(int valueFormat) => System.Numerics.BitOperations.PopCount((uint)valueFormat & 0xFFFF);

    // ValueFormat::apply_value: true when a placement or the advance along the direction is not zero; yAdvance grows
    // downward in the font and upward here, hence its negation. Device offsets are from `valueBase`: the subtable, or a
    // format 1 pair positioning's pair set.
    private static bool ApplyValue(
        ApplyContext c,
        TableReader table,
        int valueBase,
        int format,
        int values,
        ref GlyphPosition pos
    )
    {
        if (format == 0)
        {
            return false;
        }

        bool applied = false;
        bool horizontal = Directions.IsHorizontal(c.Direction);
        if ((format & ValueFormat.XPlacement) != 0)
        {
            short value = table.Int16(values);
            applied |= value != 0;
            pos.XOffset += value;
            values += 2;
        }

        if ((format & ValueFormat.YPlacement) != 0)
        {
            short value = table.Int16(values);
            applied |= value != 0;
            pos.YOffset += value;
            values += 2;
        }

        if ((format & ValueFormat.XAdvance) != 0)
        {
            if (horizontal)
            {
                short value = table.Int16(values);
                applied |= value != 0;
                pos.XAdvance += value;
            }

            values += 2;
        }

        if ((format & ValueFormat.YAdvance) != 0)
        {
            if (!horizontal)
            {
                short value = table.Int16(values);
                applied |= value != 0;
                pos.YAdvance -= value;
            }

            values += 2;
        }

        // Device tables apply only away from a variable font's default (no ppem, D8); a damaged one reads as Null.
        if ((format & ValueFormat.Devices) == 0 || !c.Font.Deltas.HasNonzeroCoords)
        {
            return applied;
        }

        if ((format & ValueFormat.XPlacementDevice) != 0)
        {
            pos.XOffset += GetDevice(c, table, valueBase, values, ref applied);
            values += 2;
        }

        if ((format & ValueFormat.YPlacementDevice) != 0)
        {
            pos.YOffset += GetDevice(c, table, valueBase, values, ref applied);
            values += 2;
        }

        if ((format & ValueFormat.XAdvanceDevice) != 0)
        {
            if (horizontal)
            {
                pos.XAdvance += GetDevice(c, table, valueBase, values, ref applied);
            }

            values += 2;
        }

        if ((format & ValueFormat.YAdvanceDevice) != 0 && !horizontal)
        {
            pos.YAdvance -= GetDevice(c, table, valueBase, values, ref applied);
        }

        return applied;
    }

    // ValueFormat::get_device: a value record's Device offset, checked when used (lazy_some_gpos), and its delta. A
    // non-Null offset counts as applied, whatever its delta.
    private static float GetDevice(ApplyContext c, TableReader table, int valueBase, int field, ref bool applied)
    {
        int offset = table.UInt16(field);
        applied |= offset != 0;
        if (offset == 0 || !c.ApplySanitizer.Offset16(field, valueBase, GlyphDefinitionTable.SanitizeDevice))
        {
            return 0;
        }

        return c.Font.Deltas.GetDeviceDelta(table, valueBase + offset, c.Buffer);
    }

    // GPOS::position_finish_offsets: attached glyphs (cursive and mark) take the offsets of the glyphs they attach to,
    // forward runs from the start and backward ones from the end (https://github.com/harfbuzz/harfbuzz/issues/5514).
    public static void PositionFinishOffsets(ShapingFont font, ShapingBuffer buffer)
    {
        if ((buffer.ScratchFlags & ScratchFlags.HasGposAttachment) == 0)
        {
            return;
        }

        int length = buffer.Len;
        GlyphPosition[] pos = buffer.Pos;
        ShapingDirection direction = buffer.Direction;

        // A mark moves back by the advances between it and its base. HarfBuzz sums them per mark, which is quadratic in
        // a long run of marks; prefix sums give the same totals (advances do not change here, and doubles hold their
        // sums exactly for whole font units).
        double[] xAdvances = AllocationHook.Allocate<double>(length + 1);
        double[] yAdvances = AllocationHook.Allocate<double>(length + 1);
        for (int k = 0; k < length; k++)
        {
            xAdvances[k + 1] = xAdvances[k] + pos[k].XAdvance;
            yAdvances[k + 1] = yAdvances[k] + pos[k].YAdvance;
        }

        var sums = new AdvanceSums(xAdvances, yAdvances);
        int nestingLevel = font.Limits.MaxNestingLevel;
        if (Directions.IsForward(direction))
        {
            for (int i = 0; i < length; i++)
            {
                if (pos[i].AttachChain != 0)
                {
                    PropagateAttachmentOffsets(pos, length, i, direction, nestingLevel, sums);
                }
            }
        }
        else
        {
            for (int i = length - 1; i >= 0; i--)
            {
                if (pos[i].AttachChain != 0)
                {
                    PropagateAttachmentOffsets(pos, length, i, direction, nestingLevel, sums);
                }
            }
        }
    }

    private readonly record struct AdvanceSums(double[] X, double[] Y);

    // propagate_attachment_offsets: recurses at most the nesting level deep, as HarfBuzz's HB_MAX_NESTING_LEVEL bound.
    private static void PropagateAttachmentOffsets(
        GlyphPosition[] pos,
        int length,
        int i,
        ShapingDirection direction,
        int nestingLevel,
        AdvanceSums sums
    )
    {
        int chain = pos[i].AttachChain;
        int type = pos[i].AttachType;
        pos[i].AttachChain = 0;

        int j = i + chain;
        if ((uint)j >= (uint)length || nestingLevel == 0)
        {
            return;
        }

        if (pos[j].AttachChain != 0)
        {
            PropagateAttachmentOffsets(pos, length, j, direction, nestingLevel - 1, sums);
        }

        if ((type & AttachType.Cursive) != 0)
        {
            if (Directions.IsHorizontal(direction))
            {
                pos[i].YOffset += pos[j].YOffset;
            }
            else
            {
                pos[i].XOffset += pos[j].XOffset;
            }
        }
        else
        {
            pos[i].XOffset += pos[j].XOffset;
            pos[i].YOffset += pos[j].YOffset;

            // A truncated 16-bit chain can point forward; HarfBuzz asserts it does not, and adds nothing for it here.
            if (j < i)
            {
                if (Directions.IsForward(direction))
                {
                    pos[i].XOffset -= (float)(sums.X[i] - sums.X[j]);
                    pos[i].YOffset -= (float)(sums.Y[i] - sums.Y[j]);
                }
                else
                {
                    pos[i].XOffset += (float)(sums.X[i + 1] - sums.X[j + 1]);
                    pos[i].YOffset += (float)(sums.Y[i + 1] - sums.Y[j + 1]);
                }
            }
        }
    }

    // PosLookupSubTable::dispatch for sanitize, as GPOS's accelerator runs it (lazy_some_gpos): value records, pair
    // sets, cursive anchors and anchor matrices are checked for their extent only, and their Device tables and anchors
    // when they are used. An unknown type is accepted unread, an unknown format of a known type after its format is
    // read, and neither applies anywhere.
    public static bool Sanitize(Sanitizer s, int position, int type)
    {
        if (type is < Single or > Extension)
        {
            return true;
        }

        if (!s.CheckStruct(position, 2))
        {
            return false;
        }

        int format = s.UInt16(position);
        switch (type)
        {
            case Single when format == 1:
                // A range coverage names many glyphs in few bytes; the budget pays for half of them.
                return s.CheckStruct(position, 6)
                    && s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.CheckOps(
                        new Coverage(s.Reader, ContextLookups.OffsetFrom(s.Reader, position, position + 2)).GetPopulation() >> 1
                    )
                    && s.CheckRange(position + 6, 2L * ValueLength(s.UInt16(position + 4)));
            case Single when format == 2:
                return s.CheckStruct(position, 8)
                    && s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.CheckArray(position + 8, s.UInt16(position + 6), 2 * ValueLength(s.UInt16(position + 4)));
            case Pair when format == 1:
            {
                if (!s.CheckStruct(position, 10))
                {
                    return false;
                }

                int stride = 2 + (2 * (ValueLength(s.UInt16(position + 4)) + ValueLength(s.UInt16(position + 6))));
                return s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16Array(
                        position + 8,
                        position,
                        static (s, set, stride) => s.CheckStruct(set, 2) && s.CheckArray(set + 2, s.UInt16(set), stride),
                        stride
                    );
            }
            case Pair when format == 2:
            {
                if (
                    !s.CheckStruct(position, 16)
                    || !s.Offset16(position + 2, position, Coverage.Sanitize)
                    || !s.Offset16(position + 8, position, ClassDefinition.Sanitize)
                    || !s.Offset16(position + 10, position, ClassDefinition.Sanitize)
                )
                {
                    return false;
                }

                int stride = 2 * (ValueLength(s.UInt16(position + 4)) + ValueLength(s.UInt16(position + 6)));
                long count = (long)s.UInt16(position + 12) * s.UInt16(position + 14);
                return s.CheckArray(position + 16, count, stride);
            }
            case Cursive when format == 1:
                return s.Offset16(position + 2, position, Coverage.Sanitize) && s.CheckArray16(position + 4, 4);
            case MarkBase or MarkMark when format == 1:
                return s.CheckStruct(position, 12)
                    && s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16(position + 4, position, Coverage.Sanitize)
                    && s.Offset16(position + 8, position, SanitizeMarkArray)
                    && s.Offset16(position + 10, position, SanitizeAnchorMatrix, (int)s.UInt16(position + 6));
            case MarkLigature when format == 1:
                return s.CheckStruct(position, 12)
                    && s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16(position + 4, position, Coverage.Sanitize)
                    && s.Offset16(position + 8, position, SanitizeMarkArray)
                    && s.Offset16(
                        position + 10,
                        position,
                        static (s, list, columns) => s.Offset16Array(list, list, SanitizeAnchorMatrix, columns),
                        (int)s.UInt16(position + 6)
                    );
            case Context:
                return ContextLookups.SanitizeContext(s, position);
            case ChainContext:
                return ContextLookups.SanitizeChainContext(s, position);
            case Extension when format == 1:
            {
                if (!s.CheckStruct(position, 8) || s.UInt16(position + 2) == Extension)
                {
                    return false;
                }

                // The extension's offset is followed without neutering: a bad one fails the lookup's own offset. A Null
                // or far one is HarfBuzz's Null subtable, which fails the format check of a known type.
                int inner = s.UInt16(position + 2);
                long target = position + (long)s.UInt32(position + 4);
                if (target == position || target > int.MaxValue)
                {
                    return inner is < Single or > Extension;
                }

                return Sanitize(s, (int)target, inner);
            }
            default:
                return true;
        }
    }

    // MarkArray::sanitize: the records and each mark anchor, which is checked in full.
    private static bool SanitizeMarkArray(Sanitizer s, int position)
    {
        if (!s.CheckArray16(position, 4))
        {
            return false;
        }

        int count = s.UInt16(position);
        for (int i = 0; i < count; i++)
        {
            int record = position + 2 + (4 * i);
            if (!s.CheckStruct(record, 4) || !s.Offset16(record + 2, position, SanitizeAnchor))
            {
                return false;
            }
        }

        return true;
    }

    // AnchorMatrix::sanitize, lazily: the rows times the columns of offsets, not their anchors.
    private static bool SanitizeAnchorMatrix(Sanitizer s, int position, int columns) =>
        s.CheckStruct(position, 2) && s.CheckArray(position + 2, (long)s.UInt16(position) * columns, 2);

    // Anchor::sanitize: format 3's Device tables are checked too.
    public static bool SanitizeAnchor(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 2))
        {
            return false;
        }

        return s.UInt16(position) switch
        {
            1 => s.CheckStruct(position, 6),
            2 => s.CheckStruct(position, 8),
            3 => s.CheckStruct(position, 10)
                && s.Offset16(position + 6, position, GlyphDefinitionTable.SanitizeDevice)
                && s.Offset16(position + 8, position, GlyphDefinitionTable.SanitizeDevice),
            _ => true,
        };
    }
}

// The ValueFormat flags HarfBuzz reads.
internal static class ValueFormat
{
    public const int XPlacement = 0x0001;
    public const int YPlacement = 0x0002;
    public const int XAdvance = 0x0004;
    public const int YAdvance = 0x0008;
    public const int XPlacementDevice = 0x0010;
    public const int YPlacementDevice = 0x0020;
    public const int XAdvanceDevice = 0x0040;
    public const int YAdvanceDevice = 0x0080;
    public const int Devices = 0x00F0;
}

// GPOS_impl::attach_type_t.
internal static class AttachType
{
    public const byte Mark = 0x01;
    public const byte Cursive = 0x02;
}
